using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using MvcBB.API.InMemory;
using MvcBB.Calendar.Api;
using MvcBB.Shared.Models.User;
using MvcBB.Shared.Models.WordFilter;

namespace MvcBB.Calendar.Tests;

/// <summary>
/// The API controller wired to the in-memory provider, with four members (an
/// event's author, another member, a Moderator and an Administrator) and a
/// forum in London time, so tests cross real clock changes. <see cref="Now"/>
/// is the API's clock and can be moved by a test.
/// </summary>
internal sealed class ApiTestHarness
{
    public const int AuthorId = 10;
    public const int MemberId = 11;
    public const int ModeratorId = 12;
    public const int AdminId = 13;

    /// <summary>The API's "now", UTC. Starts on 1 March 2026, noon.</summary>
    public DateTime Now { get; set; } = new(2026, 3, 1, 12, 0, 0, DateTimeKind.Utc);

    private DateTime _writeClock = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    public InMemoryStore CoreStore { get; } = new();
    public CalendarInMemoryStore Store { get; } = new();
    public ICalendarRepository Repository { get; }

    public ApiTestHarness(string timeZoneId = "Europe/London")
    {
        CoreStore.Users.Add(new User { Id = AuthorId, Username = "Organiser", Role = UserRole.User });
        CoreStore.Users.Add(new User { Id = MemberId, Username = "Attendee", Role = UserRole.User });
        CoreStore.Users.Add(new User { Id = ModeratorId, Username = "Steward", Role = UserRole.Moderator });
        CoreStore.Users.Add(new User { Id = AdminId, Username = "Keeper", Role = UserRole.Administrator });
        CoreStore.DisplaySettings.TimeZoneId = timeZoneId;
        Repository = new InMemoryCalendarRepository(Store, CoreStore, () => _writeClock = _writeClock.AddSeconds(1));
    }

    public void AddWordFilter(string word, string replacement) =>
        CoreStore.WordFilters.Add(new WordFilterModel
        {
            Id = CoreStore.WordFilters.Count + 1,
            Word = word,
            Replacement = replacement,
            IsActive = true
        });

    /// <summary>The controller as a member, or as a guest when <paramref name="userId"/> is null.</summary>
    public CalendarController As(int? userId)
    {
        var claims = new List<Claim>();
        if (userId is int id)
        {
            claims.Add(new Claim(ClaimTypes.NameIdentifier, id.ToString()));
            if (id == AdminId) claims.Add(new Claim(ClaimTypes.Role, "Administrator"));
            if (id == ModeratorId) claims.Add(new Claim(ClaimTypes.Role, "Moderator"));
        }
        var identity = userId.HasValue ? new ClaimsIdentity(claims, "Test") : new ClaimsIdentity();

        return new CalendarController(Repository, new InMemoryWordFilterRepository(CoreStore),
            new InMemoryDisplaySettingsRepository(CoreStore), () => Now)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) }
            }
        };
    }

    // ---- Shortcuts that go through the controller, as a member would ----

    public static SaveEventRequest Event(string title = "Watch-along", DateTime? date = null, TimeSpan? start = null, TimeSpan? end = null) => new()
    {
        Title = title,
        Description = "Bring snacks.",
        Location = "Online",
        StartDate = date ?? new DateTime(2026, 3, 10),
        StartTime = start ?? new TimeSpan(20, 0, 0),
        EndTime = end,
        AllowRsvp = true
    };

    public CalendarEvent Create(SaveEventRequest? request = null, int authorId = AuthorId) =>
        Value(As(authorId).CreateEvent(request ?? Event()));

    public List<EventOccurrence> Occurrences(int? userId, DateTime from, DateTime to) =>
        Value(As(userId).GetOccurrences(from, to)).ToList();

    public IActionResult Rsvp(int eventId, DateTime date, RsvpStatus? status, int userId = MemberId, int? reminder = null) =>
        As(userId).SetRsvp(eventId, new SetRsvpRequest { Date = date, Status = status, ReminderMinutes = reminder });

    public static T Value<T>(ActionResult<T> result) where T : class =>
        result.Value ?? (T)((ObjectResult)result.Result!).Value!;

    public static int StatusOf(IActionResult result) => result switch
    {
        ObjectResult o => o.StatusCode ?? 200,
        StatusCodeResult s => s.StatusCode,
        _ => throw new InvalidOperationException("Unexpected result " + result.GetType().Name)
    };

    public static int StatusOf<T>(ActionResult<T> result) =>
        result.Result == null ? 200 : StatusOf(result.Result);
}
