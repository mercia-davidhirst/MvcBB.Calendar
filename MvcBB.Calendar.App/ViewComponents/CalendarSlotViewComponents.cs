using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using MvcBB.ModKit;

namespace MvcBB.Calendar.App.ViewComponents
{
    // View components this mod renders into core's view slots (see
    // CalendarAppMod.GetSlotContributions). Core only invokes them while the
    // mod is enabled. Views use explicit paths under Views/Calendar/ so they
    // can't collide with another assembly's views.

    /// <summary>layout.head: the mod's stylesheet, served from the DLL at /_mods/calendar/.</summary>
    public class CalendarStylesheetViewComponent : ViewComponent
    {
        // Guests get it too: the calendar may be open to them, and the
        // home page card can show for them.
        public IViewComponentResult Invoke(PageSlotContext context) =>
            View("~/Views/Calendar/Slots/Stylesheet.cshtml");
    }

    /// <summary>
    /// home.right: the next few events. Shown to members, and to guests when
    /// the calendar is open to them (the API decides; a refusal shows nothing).
    /// </summary>
    public class CalendarHomeUpcomingViewComponent : ViewComponent
    {
        public const int Count = 5;
        public const int Days = 60;
        private static readonly TimeSpan CacheDuration = TimeSpan.FromSeconds(60);
        private static readonly TimeSpan SharedCacheDuration = TimeSpan.FromMinutes(10);
        private static readonly TimeSpan BirthdaysCacheDuration = TimeSpan.FromMinutes(10);

        private readonly ICalendarService _service;
        private readonly IMemoryCache _cache;
        private readonly ILogger<CalendarHomeUpcomingViewComponent> _logger;

        public CalendarHomeUpcomingViewComponent(ICalendarService service, IMemoryCache cache, ILogger<CalendarHomeUpcomingViewComponent> logger)
        {
            _service = service;
            _cache = cache;
            _logger = logger;
        }

        public async Task<IViewComponentResult> InvokeAsync(PageSlotContext context)
        {
            // The list includes the viewer's own private events and answers, so
            // it's cached per member (and once for all guests), for a minute.
            var cacheKey = "mods:calendar:home-upcoming:" + (context.ViewerUserId ?? "guest");
            // Started up front so, on a cold cache, it runs alongside the other
            // calls rather than after them (it's cached in the service otherwise).
            var formatsTask = _service.GetSiteFormatsAsync();

            if (!_cache.TryGetValue(cacheKey, out HomeUpcomingModel? model) || model == null)
            {
                try
                {
                    // The upcoming list is the only viewer-specific part, so it
                    // runs alongside the shared "today and birthdays" lookup
                    // instead of after it (they were three calls in a row).
                    var upcomingTask = _service.GetUpcomingAsync(Count, Days);
                    var birthdaysTask = GetTodaysBirthdaysAsync();
                    await Task.WhenAll(upcomingTask, birthdaysTask);

                    model = new HomeUpcomingModel(upcomingTask.Result, birthdaysTask.Result);
                    _cache.Set(cacheKey, model, CacheDuration);
                }
                catch (CalendarServiceException ex) when (ex.SignInRequired)
                {
                    // A guest, and the calendar isn't open to guests.
                    return Content(string.Empty);
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or CalendarServiceException)
                {
                    _logger.LogWarning(ex, "Calendar: couldn't load the upcoming events for the home page.");
                    return Content(string.Empty);
                }
            }

            ViewBag.Formats = await formatsTask;
            ViewBag.SignedIn = context.ViewerIsSignedIn;
            return View("~/Views/Calendar/Slots/HomeUpcoming.cshtml", model);
        }

        /// <summary>
        /// Today's birthdays. They're the same for every viewer, so the forum
        /// date and the birthdays-on setting are cached once for everyone for a
        /// minute, and the day's birthdays for ten (members' birthdays change
        /// rarely, and the cache key carries the date, so it rolls over at
        /// midnight). A viewer who isn't allowed to see the calendar never gets
        /// here with a result: their upcoming call is refused first.
        /// </summary>
        private async Task<List<MemberBirthdayDto>> GetTodaysBirthdaysAsync()
        {
            if (!_cache.TryGetValue(SharedKey, out SharedInfo? shared) || shared == null)
            {
                var info = await _service.GetInfoAsync();
                shared = new SharedInfo(info.Settings.ShowBirthdays, info.Today);

                // Ten minutes, but never past the forum's midnight, so the
                // date (and today's birthdays) roll over on time.
                var ttl = SharedCacheDuration;
                if (info.Now != default && info.Today != default)
                {
                    var untilMidnight = info.Today.AddDays(1) - info.Now;
                    if (untilMidnight < ttl) ttl = untilMidnight > TimeSpan.FromSeconds(1) ? untilMidnight : TimeSpan.FromSeconds(1);
                }
                _cache.Set(SharedKey, shared, ttl);
            }

            if (!shared.ShowBirthdays || shared.Today == default) return new List<MemberBirthdayDto>();

            var key = "mods:calendar:home-birthdays:" + shared.Today.ToString("yyyyMMdd");
            if (_cache.TryGetValue(key, out List<MemberBirthdayDto>? birthdays) && birthdays != null)
                return birthdays;

            birthdays = await _service.GetBirthdaysAsync(shared.Today, shared.Today.AddDays(1));
            _cache.Set(key, birthdays, BirthdaysCacheDuration);
            return birthdays;
        }

        private const string SharedKey = "mods:calendar:home-shared";

        private sealed record SharedInfo(bool ShowBirthdays, DateTime Today);
    }

    /// <summary>
    /// layout.navbar: a calendar icon with a badge counting the member's events
    /// (going or maybe) that start in the next 24 hours, linking to My events.
    /// Kept up to date by calendar-reminders.js.
    /// </summary>
    public class CalendarRemindersNavViewComponent : ViewComponent
    {
        private readonly ICalendarService _service;

        public CalendarRemindersNavViewComponent(ICalendarService service) => _service = service;

        public async Task<IViewComponentResult> InvokeAsync(PageSlotContext context)
        {
            if (!context.ViewerIsSignedIn) return Content(string.Empty);
            var summary = await ReminderData.GetAsync(HttpContext, _service);
            return View("~/Views/Calendar/Slots/RemindersNav.cshtml", summary?.NextDayCount ?? 0);
        }
    }

    /// <summary>
    /// layout.toasts: the reminder toast and the script that polls for due
    /// reminders. Each reminder shows once per browser.
    /// </summary>
    public class CalendarRemindersToastViewComponent : ViewComponent
    {
        public IViewComponentResult Invoke(PageSlotContext context) =>
            context.ViewerIsSignedIn
                ? View("~/Views/Calendar/Slots/RemindersToast.cshtml")
                : Content(string.Empty);
    }

    /// <summary>The member's reminder summary, loaded at most once per page.</summary>
    internal static class ReminderData
    {
        private static readonly object ItemsKey = new();

        public static async Task<ReminderSummaryDto?> GetAsync(HttpContext httpContext, ICalendarService service)
        {
            if (httpContext.Items.TryGetValue(ItemsKey, out var cached))
                return (ReminderSummaryDto?)cached;

            ReminderSummaryDto? summary;
            try
            {
                summary = await service.GetRemindersAsync();
            }
            catch (CalendarServiceException)
            {
                // Never break the layout over the badge.
                summary = null;
            }
            httpContext.Items[ItemsKey] = summary;
            return summary;
        }
    }
}
