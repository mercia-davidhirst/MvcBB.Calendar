using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using MvcBB.Shared.Models.BBCode;

namespace MvcBB.Calendar.App
{
    public class CalendarService : ICalendarService
    {
        private const string Base = "api/mods/calendar/";
        private const string SmiliesCacheKey = "mods:calendar:smilies";
        private const string FormatsCacheKey = "mods:calendar:site-formats";
        private static readonly TimeSpan CoreCacheDuration = TimeSpan.FromMinutes(5);

        // Enums travel as numbers; the converter also accepts names, in case
        // the API is ever configured to write them that way.
        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            PropertyNameCaseInsensitive = true,
            Converters = { new JsonStringEnumConverter(allowIntegerValues: true) }
        };

        private readonly HttpClient _httpClient;
        private readonly IHttpContextAccessor _httpContextAccessor;
        private readonly IMemoryCache _cache;
        private readonly ILogger<CalendarService> _logger;

        public CalendarService(IHttpClientFactory httpClientFactory, IHttpContextAccessor httpContextAccessor,
            IMemoryCache cache, ILogger<CalendarService> logger)
        {
            _httpClient = httpClientFactory.CreateClient(CalendarAppMod.HttpClientName);
            _httpContextAccessor = httpContextAccessor;
            _cache = cache;
            _logger = logger;
        }

        // ---- Calendar ----

        public async Task<CalendarInfoDto> GetInfoAsync() =>
            await GetAsync<CalendarInfoDto>(Base + "info") ?? new CalendarInfoDto();

        public async Task<List<EventOccurrenceDto>> GetOccurrencesAsync(DateTime from, DateTime to, int? categoryId)
        {
            var url = new StringBuilder(Base).Append("occurrences?from=").Append(Day(from)).Append("&to=").Append(Day(to));
            if (categoryId is int id) url.Append("&categoryId=").Append(id.ToString(CultureInfo.InvariantCulture));
            return await GetAsync<List<EventOccurrenceDto>>(url.ToString()) ?? new List<EventOccurrenceDto>();
        }

        public async Task<List<EventOccurrenceDto>> GetUpcomingAsync(int count, int days) =>
            await GetAsync<List<EventOccurrenceDto>>(Base + "occurrences/upcoming?count=" + count.ToString(CultureInfo.InvariantCulture)
                + "&days=" + days.ToString(CultureInfo.InvariantCulture)) ?? new List<EventOccurrenceDto>();

        public async Task<List<MemberBirthdayDto>> GetBirthdaysAsync(DateTime from, DateTime to) =>
            await GetAsync<List<MemberBirthdayDto>>(Base + "birthdays?from=" + Day(from) + "&to=" + Day(to)) ?? new List<MemberBirthdayDto>();

        // ---- Events ----

        public Task<EventDetailsDto?> GetEventAsync(int id, DateTime? date) =>
            GetAsync<EventDetailsDto>($"{Base}events/{id}" + (date.HasValue ? "?date=" + Day(date.Value) : string.Empty));

        public async Task<List<CalendarEventDto>> GetMyEventsAsync() =>
            await GetAsync<List<CalendarEventDto>>(Base + "events/mine") ?? new List<CalendarEventDto>();

        public async Task<CalendarEventDto> CreateEventAsync(EventFormModel form) =>
            (await SendAsync<CalendarEventDto>(HttpMethod.Post, Base + "events", Payload(form)))!;

        public async Task<CalendarEventDto> UpdateEventAsync(int id, EventFormModel form) =>
            (await SendAsync<CalendarEventDto>(HttpMethod.Put, $"{Base}events/{id}", Payload(form)))!;

        public Task DeleteEventAsync(int id) => SendAsync<JsonElement>(HttpMethod.Delete, $"{Base}events/{id}", null);

        // ---- RSVPs and reminders ----

        public async Task<RsvpResultDto> SetRsvpAsync(int id, DateTime date, RsvpStatus? status, int? reminderMinutes) =>
            await SendAsync<RsvpResultDto>(HttpMethod.Put, $"{Base}events/{id}/rsvp",
                new { date = Day(date), status = (int?)status, reminderMinutes }) ?? new RsvpResultDto();

        public async Task<List<EventOccurrenceDto>> GetMyRsvpsAsync() =>
            await GetAsync<List<EventOccurrenceDto>>(Base + "rsvps/mine") ?? new List<EventOccurrenceDto>();

        public async Task<ReminderSummaryDto> GetRemindersAsync() =>
            await GetAsync<ReminderSummaryDto>(Base + "reminders") ?? new ReminderSummaryDto();

        // ---- Administration ----

        public Task AddCategoryAsync(string name, string colour, int sortOrder) =>
            SendAsync<JsonElement>(HttpMethod.Post, Base + "categories", new { name, colour, sortOrder });

        public Task UpdateCategoryAsync(int id, string name, string colour, int sortOrder) =>
            SendAsync<JsonElement>(HttpMethod.Put, $"{Base}categories/{id}", new { name, colour, sortOrder });

        public Task DeleteCategoryAsync(int id) => SendAsync<JsonElement>(HttpMethod.Delete, $"{Base}categories/{id}", null);

        public Task SaveSettingsAsync(CalendarSettingsDto settings) =>
            SendAsync<JsonElement>(HttpMethod.Put, Base + "settings", new
            {
                guestsCanView = settings.GuestsCanView,
                whoCanPost = (int)settings.WhoCanPost,
                firstDayOfWeek = (int)settings.FirstDayOfWeek,
                showBirthdays = settings.ShowBirthdays
            });

        // ---- Core ----

        public async Task<SiteFormats> GetSiteFormatsAsync()
        {
            if (_cache.TryGetValue(FormatsCacheKey, out SiteFormats? cached) && cached != null)
                return cached;

            try
            {
                // Core's public display settings: the same formats every core page uses.
                var response = await _httpClient.GetAsync("api/settings/display");
                response.EnsureSuccessStatusCode();
                var settings = await DeserializeAsync<DisplayFormats>(response);
                var formats = new SiteFormats(
                    ValidFormat(settings?.DateFormat, SiteFormats.Default.DateFormat),
                    ValidFormat(settings?.TimeFormat, SiteFormats.Default.TimeFormat));
                _cache.Set(FormatsCacheKey, formats, CoreCacheDuration);
                return formats;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
            {
                _logger.LogWarning(ex, "Calendar: couldn't load the site's date and time formats, so it uses the defaults.");
                return SiteFormats.Default;
            }
        }

        public async Task<Dictionary<string, string>> GetSmiliesAsync()
        {
            if (_cache.TryGetValue(SmiliesCacheKey, out Dictionary<string, string>? cached) && cached != null)
                return cached;

            try
            {
                // Core's own read-only smilie list, the same one its post editor uses.
                var response = await _httpClient.GetAsync("api/bbcode/smilies");
                response.EnsureSuccessStatusCode();
                var smilies = await DeserializeAsync<List<SmilieModel>>(response) ?? new List<SmilieModel>();
                var result = SmilieMarkup.ToDictionary(smilies);
                _cache.Set(SmiliesCacheKey, result, CoreCacheDuration);
                return result;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
            {
                _logger.LogWarning(ex, "Calendar: couldn't load smilies, so they show as plain text.");
                return new Dictionary<string, string>();
            }
        }

        // ---- Plumbing ----

        private static string Day(DateTime date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        private static string? Time(TimeSpan? time) => time?.ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture);

        private static object Payload(EventFormModel form) => new
        {
            title = form.Title,
            description = form.Description ?? string.Empty,
            location = form.Location ?? string.Empty,
            startDate = form.StartDate.HasValue ? Day(form.StartDate.Value) : null,
            startTime = form.IsAllDay ? null : Time(form.StartTime),
            endDate = form.EndDate.HasValue ? Day(form.EndDate.Value) : null,
            endTime = form.IsAllDay ? null : Time(form.EndTime),
            isAllDay = form.IsAllDay,
            categoryId = form.CategoryId,
            visibility = (int)(form.IsPrivate ? EventVisibility.Private : EventVisibility.Public),
            allowRsvp = !form.IsPrivate && form.AllowRsvp,
            capacity = !form.IsPrivate && form.AllowRsvp ? form.Capacity : null,
            recurrence = (int)form.Recurrence,
            recurrenceInterval = form.Recurrence == RecurrenceFrequency.None ? 1 : form.RecurrenceInterval,
            recurrenceUntil = form.Recurrence != RecurrenceFrequency.None && form.RecurrenceUntil.HasValue ? Day(form.RecurrenceUntil.Value) : null
        };

        /// <summary>A format string that actually formats, or the fallback.</summary>
        private static string ValidFormat(string? format, string fallback)
        {
            if (string.IsNullOrWhiteSpace(format)) return fallback;
            try
            {
                _ = new DateTime(2026, 1, 31, 13, 45, 0).ToString(format, CultureInfo.InvariantCulture);
                return format;
            }
            catch (FormatException)
            {
                return fallback;
            }
        }

        private async Task<T?> GetAsync<T>(string url)
        {
            var response = await _httpClient.SendAsync(WithToken(new HttpRequestMessage(HttpMethod.Get, url)));
            if (response.StatusCode == HttpStatusCode.NotFound) return default;
            await EnsureSuccessAsync(response);
            return await DeserializeAsync<T>(response);
        }

        private async Task<T?> SendAsync<T>(HttpMethod method, string url, object? payload)
        {
            var request = new HttpRequestMessage(method, url);
            if (payload != null)
                request.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
            var response = await _httpClient.SendAsync(WithToken(request));
            await EnsureSuccessAsync(response);
            return await DeserializeAsync<T>(response);
        }

        /// <summary>Adds the signed-in member's own token, if there is one. Guests' reads go without.</summary>
        private HttpRequestMessage WithToken(HttpRequestMessage request)
        {
            var token = _httpContextAccessor.HttpContext?.User.FindFirst("api_token")?.Value;
            if (!string.IsNullOrEmpty(token))
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            return request;
        }

        internal static async Task<T?> DeserializeAsync<T>(HttpResponseMessage response)
        {
            var body = await response.Content.ReadAsStringAsync();
            if (string.IsNullOrWhiteSpace(body)) return default;
            return JsonSerializer.Deserialize<T>(body, JsonOptions);
        }

        internal static async Task EnsureSuccessAsync(HttpResponseMessage response)
        {
            if (response.IsSuccessStatusCode) return;

            var body = await response.Content.ReadAsStringAsync();
            string? message = null;
            try
            {
                using var document = JsonDocument.Parse(body);
                var root = document.RootElement;
                if (root.ValueKind == JsonValueKind.Object)
                {
                    if (root.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String)
                        message = m.GetString();
                    // Model validation failure: ValidationProblemDetails with an "errors" map.
                    else if (root.TryGetProperty("errors", out var errors) && errors.ValueKind == JsonValueKind.Object)
                        message = errors.EnumerateObject().SelectMany(e => e.Value.EnumerateArray()).Select(v => v.GetString()).FirstOrDefault(s => !string.IsNullOrEmpty(s));
                }
            }
            catch (JsonException)
            {
                // Not a JSON error body - fall through to the generic messages below.
            }

            throw response.StatusCode switch
            {
                HttpStatusCode.Unauthorized => new CalendarServiceException(message ?? "Please log in to continue.", signInRequired: true),
                HttpStatusCode.NotFound => new CalendarServiceException(message ?? "That couldn't be found. It may have been deleted.", notFound: true),
                HttpStatusCode.Forbidden => new CalendarServiceException(message ?? "You don't have permission to do that."),
                _ when message != null => new CalendarServiceException(message),
                _ => new CalendarServiceException("The calendar couldn't do that just now. Please try again.")
            };
        }

        /// <summary>The two fields of core's DisplaySettings the calendar uses.</summary>
        private sealed class DisplayFormats
        {
            public string? DateFormat { get; set; }
            public string? TimeFormat { get; set; }
        }
    }

    internal static class SmilieMarkup
    {
        /// <summary>Same shape as core's IMvcBBCodeService.GetAvailableSmiliesAsync: code to encoded image markup.</summary>
        public static Dictionary<string, string> ToDictionary(IEnumerable<SmilieModel> smilies)
        {
            var result = new Dictionary<string, string>();
            foreach (var s in smilies.Where(s => s.IsActive && !string.IsNullOrEmpty(s.Code)).OrderBy(s => s.SortOrder))
            {
                result.TryAdd(s.Code,
                    $"<img src=\"{WebUtility.HtmlEncode(s.ImagePath)}\" alt=\"{WebUtility.HtmlEncode(s.Description)}\" class=\"smilie\" />");
            }
            return result;
        }
    }
}
