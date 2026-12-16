using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using MvcBB.ModKit;
using MvcBB.Shared.Interfaces;
using MvcBB.Shared.Services;

namespace MvcBB.Calendar.Api
{
    /// <summary>
    /// The calendar's HTTP endpoints. Who may do what is decided by
    /// <see cref="CalendarAccess"/>, here, not by which buttons the App shows.
    ///
    /// Reads are open to guests only when an Administrator has allowed it
    /// (CalendarSettings.GuestsCanView); everything else needs a signed-in
    /// member, and categories and settings need an Administrator.
    ///
    /// Dates and times come in and go out in the forum's own time zone (core's
    /// Admin &gt; Settings), alongside the stored UTC times, so the App never
    /// converts. Repeating events are expanded here, per query.
    ///
    /// Core's word filter is applied to every piece of member-written text
    /// (titles, descriptions, locations) before it's saved, the same way core
    /// filters posts.
    /// </summary>
    [Mod(CalendarMod.ModId)]
    [ApiController]
    [Route("api/mods/calendar")]
    [Authorize]
    public class CalendarController : ControllerBase
    {
        public const int DefaultUpcoming = 5;
        public const int MaxUpcoming = 50;
        public const int DefaultUpcomingDays = 60;
        public const int MaxMine = 100;
        public const int NextOccurrencesShown = 5;
        public const int MaxRsvpsListed = 200;

        private const string GuestsNotAllowed = "Please sign in to see the calendar.";

        private readonly ICalendarRepository _repository;
        private readonly IWordFilterRepository _wordFilters;
        private readonly IDisplaySettingsRepository _displaySettings;
        private readonly Func<DateTime> _utcNow;
        private readonly ILogger _logger;
        private CalendarClock? _clock;

        public CalendarController(ICalendarRepository repository, IWordFilterRepository wordFilters, IDisplaySettingsRepository displaySettings,
            ILogger<CalendarController> logger)
            : this(repository, wordFilters, displaySettings, () => DateTime.UtcNow, logger)
        {
        }

        internal CalendarController(ICalendarRepository repository, IWordFilterRepository wordFilters,
            IDisplaySettingsRepository displaySettings, Func<DateTime> utcNow, ILogger? logger = null)
        {
            _repository = repository;
            _wordFilters = wordFilters;
            _displaySettings = displaySettings;
            _utcNow = utcNow;
            _logger = logger ?? NullLogger.Instance;
        }

        /// <summary>The forum's time zone and the time now, read once per request.</summary>
        private CalendarClock Clock => _clock ??= new CalendarClock(ForumTimeZone.Resolve(_displaySettings.Get().TimeZoneId), _utcNow);

        // ================= Calendar =================

        /// <summary>The settings, the categories, today's date, and what the viewer may add.</summary>
        [AllowAnonymous]
        [HttpGet("info")]
        public ActionResult<CalendarInfo> GetInfo()
        {
            var viewer = Viewer;
            var settings = _repository.GetSettings();
            return Ok(new CalendarInfo
            {
                Settings = settings,
                Categories = _repository.GetCategories(),
                Today = Clock.LocalNow.Date,
                Now = Clock.LocalNow,
                CanPost = viewer.UserId.HasValue,
                CanPostPublic = CalendarAccess.CanCreate(EventVisibility.Public, viewer.UserId, viewer.IsStaff, settings)
            });
        }

        /// <summary>
        /// Every occurrence the viewer can see that overlaps the forum dates
        /// [<paramref name="from"/>, <paramref name="to"/>), earliest first,
        /// with RSVP counts and the viewer's own answers.
        /// </summary>
        [AllowAnonymous]
        [HttpGet("occurrences")]
        public ActionResult<IEnumerable<EventOccurrence>> GetOccurrences(DateTime from, DateTime to, int? categoryId = null)
        {
            var viewer = Viewer;
            if (!CalendarAccess.CanViewCalendar(viewer.UserId, _repository.GetSettings())) return SignInRequired();

            var fromLocal = from.Date;
            var toLocal = to.Date;
            if (toLocal <= fromLocal) return BadRequest(new { message = "The end of the range must be after its start." });
            if ((toLocal - fromLocal).TotalDays > CalendarLimits.MaxRangeDays)
                return BadRequest(new { message = $"Ask for at most {CalendarLimits.MaxRangeDays} days at a time." });
            if (fromLocal < CalendarLimits.EarliestDate || toLocal > CalendarLimits.LatestDate.AddDays(1))
                return BadRequest(new { message = "That date is out of range." });

            return Ok(Expand(fromLocal, toLocal, viewer.UserId, categoryId));
        }

        /// <summary>The next occurrences that haven't ended yet, soonest first (the home page card and the upcoming list).</summary>
        [AllowAnonymous]
        [HttpGet("occurrences/upcoming")]
        public ActionResult<IEnumerable<EventOccurrence>> GetUpcoming(int count = DefaultUpcoming, int days = DefaultUpcomingDays, int? categoryId = null)
        {
            var viewer = Viewer;
            if (!CalendarAccess.CanViewCalendar(viewer.UserId, _repository.GetSettings())) return SignInRequired();

            var now = Clock.LocalNow;
            var upcoming = Expand(now, now.AddDays(Math.Clamp(days, 1, CalendarLimits.MaxUpcomingDays)), viewer.UserId, categoryId, fillRsvps: false)
                .Where(o => !Clock.HasEnded(o))
                .Take(Math.Clamp(count, 1, MaxUpcoming))
                .ToList();
            FillRsvps(upcoming, viewer.UserId);
            return Ok(upcoming);
        }

        /// <summary>
        /// Members' birthdays (from their core profiles) on the forum dates
        /// [<paramref name="from"/>, <paramref name="to"/>), with the age they
        /// turn when they gave a birth year. Empty when an Administrator has
        /// turned birthdays off. A birthday on 29 February shows on the 28th in
        /// other years.
        /// </summary>
        [AllowAnonymous]
        [HttpGet("birthdays")]
        public ActionResult<IEnumerable<MemberBirthday>> GetBirthdays(DateTime from, DateTime to)
        {
            var settings = _repository.GetSettings();
            if (!CalendarAccess.CanViewCalendar(Viewer.UserId, settings)) return SignInRequired();

            var fromDate = from.Date;
            var toDate = to.Date;
            if (toDate <= fromDate) return BadRequest(new { message = "The end of the range must be after its start." });
            if ((toDate - fromDate).TotalDays > CalendarLimits.MaxRangeDays)
                return BadRequest(new { message = $"Ask for at most {CalendarLimits.MaxRangeDays} days at a time." });
            if (fromDate < CalendarLimits.EarliestDate || toDate > CalendarLimits.LatestDate.AddDays(1))
                return BadRequest(new { message = "That date is out of range." });
            if (!settings.ShowBirthdays) return Ok(Array.Empty<MemberBirthday>());

            var months = new HashSet<int>();
            for (var day = fromDate; day < toDate; day = day.AddDays(1))
                months.Add(day.Month);

            IReadOnlyList<MemberBirthdayRow> rows;
            try
            {
                rows = _repository.GetBirthdays(months);
            }
            catch (Exception ex)
            {
                // A core older than 1.4.0 has no birthday columns. Leave
                // birthdays out rather than break the calendar.
                _logger.LogWarning(ex, "Calendar: couldn't read members' birthdays, so none are shown. Is core's v1.4.0 upgrade installed?");
                return Ok(Array.Empty<MemberBirthday>());
            }

            var birthdays = new List<MemberBirthday>();
            foreach (var row in rows)
            {
                for (var year = fromDate.Year; year <= toDate.AddDays(-1).Year; year++)
                {
                    if (row.Month is < 1 or > 12 || row.Day is < 1 or > 31) continue;
                    var date = Birthday.InYear(row.Day, row.Month, year);
                    if (date < fromDate || date >= toDate) continue;
                    if (row.Year is int born && born > year) continue;
                    birthdays.Add(new MemberBirthday
                    {
                        UserId = row.UserId,
                        Username = row.Username,
                        Date = date,
                        AgeTurning = Birthday.AgeTurning(row.Year, year)
                    });
                }
            }
            return Ok(birthdays.OrderBy(b => b.Date).ThenBy(b => b.Username, StringComparer.OrdinalIgnoreCase).ToList());
        }

        // ================= Events =================

        /// <summary>
        /// One occurrence of an event, with who's coming. Without a
        /// <paramref name="date"/>, the next one that hasn't ended (or the
        /// first, if they all have).
        /// </summary>
        [AllowAnonymous]
        [HttpGet("events/{id:int}")]
        public ActionResult<EventDetails> GetEvent(int id, DateTime? date = null)
        {
            var viewer = Viewer;
            if (!CalendarAccess.CanViewCalendar(viewer.UserId, _repository.GetSettings())) return SignInRequired();

            var e = _repository.GetEvent(id);
            if (e == null || !CalendarAccess.CanView(e, viewer.UserId)) return EventNotFound();
            Clock.Localise(e);

            DateTime? start = date.HasValue ? RecurrenceRules.StartOn(e, date.Value) : NextOrFirstStart(e);
            if (start == null) return NotFound(new { message = "That event doesn't happen on that day." });

            var occurrence = Clock.Occurrence(e, start.Value);
            var next = e.Recurrence == RecurrenceFrequency.None
                ? new List<EventOccurrence>()
                : RecurrenceRules.StartsBetween(e, start.Value.AddMinutes(1), start.Value.AddDays(CalendarLimits.MaxUpcomingDays * 2))
                    .Where(s => s > start.Value)
                    .Take(NextOccurrencesShown)
                    .Select(s => Clock.Occurrence(e, s))
                    .ToList();

            FillRsvps(next.Prepend(occurrence).ToList(), viewer.UserId);
            var hasEnded = Clock.HasEnded(occurrence);

            return Ok(new EventDetails
            {
                Occurrence = occurrence,
                Attendees = CalendarAccess.TakesRsvps(e) ? _repository.GetAttendees(e.Id, occurrence.Date) : Array.Empty<EventRsvp>(),
                NextOccurrences = next,
                Permissions = CalendarAccess.For(occurrence, viewer.UserId, viewer.IsStaff, hasEnded)
            });
        }

        /// <summary>The events the signed-in member added, newest first.</summary>
        [HttpGet("events/mine")]
        public ActionResult<IEnumerable<CalendarEvent>> Mine()
        {
            if (Viewer.UserId is not int userId) return Unauthorized();
            return Ok(_repository.GetByAuthor(userId, MaxMine).Select(Clock.Localise).ToList());
        }

        [HttpPost("events")]
        public ActionResult<CalendarEvent> CreateEvent(SaveEventRequest body)
        {
            var viewer = Viewer;
            if (viewer.UserId is not int userId) return Unauthorized();

            var settings = _repository.GetSettings();
            if (!CalendarAccess.CanCreate(body.Visibility, userId, viewer.IsStaff, settings))
                return NotAllowed("Only moderators and administrators can add public events. You can still add a private one for yourself.");

            var (built, problem) = Build(body);
            if (built == null) return BadRequest(new { message = problem });

            built.AuthorUserId = userId;
            var created = Clock.Localise(_repository.AddEvent(built));
            return CreatedAtAction(nameof(GetEvent), new { id = created.Id }, created);
        }

        [HttpPut("events/{id:int}")]
        public ActionResult<CalendarEvent> UpdateEvent(int id, SaveEventRequest body)
        {
            var viewer = Viewer;
            if (viewer.UserId is not int userId) return Unauthorized();

            var existing = _repository.GetEvent(id);
            if (existing == null || !CalendarAccess.CanView(existing, userId)) return EventNotFound();
            if (!CalendarAccess.CanEdit(existing, userId, viewer.IsStaff)) return NotAllowed("You can't edit this event.");

            // Only the author switches an event between public and private: staff
            // making a member's event private would hide it from staff themselves.
            if (body.Visibility != existing.Visibility && !CalendarAccess.IsAuthor(existing, userId))
                return NotAllowed("Only the event's author can change who can see it.");
            if (body.Visibility == EventVisibility.Public && existing.Visibility == EventVisibility.Private
                && !CalendarAccess.CanCreate(EventVisibility.Public, userId, viewer.IsStaff, _repository.GetSettings()))
                return NotAllowed("Only moderators and administrators can add public events.");

            var (built, problem) = Build(body);
            if (built == null) return BadRequest(new { message = problem });

            Clock.Localise(existing);
            built.Id = id;
            built.AuthorUserId = existing.AuthorUserId;
            var builtLocalDate = Clock.ToLocal(built.StartsAt).Date;
            DateTime? moveRsvpsTo = existing.Recurrence == RecurrenceFrequency.None && built.Recurrence == RecurrenceFrequency.None
                && existing.LocalStartsAt.Date != builtLocalDate
                    ? builtLocalDate
                    : null;

            _repository.UpdateEvent(built, moveRsvpsTo);
            return Ok(Clock.Localise(_repository.GetEvent(id)!));
        }

        /// <summary>Deletes an event with every answer to it (its author, or staff for a public event).</summary>
        [HttpDelete("events/{id:int}")]
        public IActionResult DeleteEvent(int id)
        {
            var viewer = Viewer;
            if (viewer.UserId is not int userId) return Unauthorized();

            var existing = _repository.GetEvent(id);
            if (existing == null || !CalendarAccess.CanView(existing, userId)) return EventNotFound();
            if (!CalendarAccess.CanDelete(existing, userId, viewer.IsStaff)) return NotAllowed("You can't delete this event.");

            _repository.DeleteEvent(id);
            return NoContent();
        }

        // ================= RSVPs and reminders =================

        /// <summary>
        /// Sets (or, with no status, takes back) the member's answer to one
        /// occurrence, with an optional reminder. "Going" is refused once the
        /// occurrence is full; nothing is accepted once it's over.
        /// </summary>
        [HttpPut("events/{id:int}/rsvp")]
        public IActionResult SetRsvp(int id, SetRsvpRequest body)
        {
            if (Viewer.UserId is not int userId) return Unauthorized();

            var e = _repository.GetEvent(id);
            if (e == null || !CalendarAccess.CanView(e, userId)) return EventNotFound();
            if (!CalendarAccess.TakesRsvps(e)) return BadRequest(new { message = "This event doesn't take RSVPs." });
            if (body.Date is not DateTime date) return BadRequest(new { message = "Please say which day you're answering for." });

            Clock.Localise(e);
            var start = RecurrenceRules.StartOn(e, date);
            if (start == null) return BadRequest(new { message = "That event doesn't happen on that day." });

            var occurrence = Clock.Occurrence(e, start.Value);
            if (Clock.HasEnded(occurrence)) return Conflict(new { message = "That event is over, so RSVPs are closed." });

            if (body.Status is not RsvpStatus status)
            {
                _repository.RemoveRsvp(id, occurrence.Date, userId);
            }
            else
            {
                if (!Enum.IsDefined(status)) return BadRequest(new { message = "Unknown answer." });
                if (body.ReminderMinutes is int minutes && !CalendarLimits.ReminderMinutes.Contains(minutes))
                    return BadRequest(new { message = "Please pick one of the reminder times offered." });

                var result = _repository.SetRsvp(new EventRsvp
                {
                    EventId = id,
                    OccurrenceDate = occurrence.Date,
                    UserId = userId,
                    Status = status,
                    ReminderMinutes = body.ReminderMinutes
                }, e.Capacity);
                if (result == RsvpResult.Full)
                    return Conflict(new { message = "Sorry, this event is full. You can still say you might go." });
            }

            FillRsvps(new List<EventOccurrence> { occurrence }, userId);
            return Ok(new
            {
                status = occurrence.ViewerRsvp,
                reminderMinutes = occurrence.ViewerReminderMinutes,
                goingCount = occurrence.GoingCount,
                maybeCount = occurrence.MaybeCount
            });
        }

        /// <summary>The occurrences the member is going to (or might), that haven't ended, soonest first.</summary>
        [HttpGet("rsvps/mine")]
        public ActionResult<IEnumerable<EventOccurrence>> MyRsvps()
        {
            if (Viewer.UserId is not int userId) return Unauthorized();
            var mine = MyUpcomingRsvps(userId).Take(MaxRsvpsListed).ToList();
            FillRsvps(mine, userId);
            return Ok(mine);
        }

        /// <summary>
        /// Reminders that are due (their time before the start has come, and
        /// the occurrence hasn't started), and how many of the member's events
        /// start in the next 24 hours. Polled by the App's reminder script.
        /// </summary>
        [HttpGet("reminders")]
        public ActionResult<ReminderSummary> Reminders()
        {
            if (Viewer.UserId is not int userId) return Unauthorized();

            var now = Clock.UtcNow;
            var mine = MyUpcomingRsvps(userId).ToList();
            return Ok(new ReminderSummary
            {
                Due = mine.Where(o => o.ViewerReminderMinutes is int minutes
                        && now >= o.StartsAt.AddMinutes(-minutes) && now < o.StartsAt).ToList(),
                NextDayCount = mine.Count(o => o.StartsAt > now && o.StartsAt <= now.AddHours(24))
            });
        }

        // ================= Categories and settings (Administrators) =================

        [HttpPost("categories")]
        public ActionResult<CalendarCategory> AddCategory(SaveCategoryRequest body)
        {
            if (!CalendarAccess.CanManage(Viewer.IsAdmin)) return NotAllowed("Only administrators can manage categories.");
            var name = body.Name.Trim();
            if (name.Length == 0) return BadRequest(new { message = "Please give the category a name." });
            var created = _repository.AddCategory(new CalendarCategory { Name = Truncate(name, CalendarLimits.CategoryNameLength), Colour = body.Colour.ToLowerInvariant(), SortOrder = body.SortOrder });
            return Ok(created);
        }

        [HttpPut("categories/{id:int}")]
        public IActionResult UpdateCategory(int id, SaveCategoryRequest body)
        {
            if (!CalendarAccess.CanManage(Viewer.IsAdmin)) return NotAllowed("Only administrators can manage categories.");
            if (_repository.GetCategory(id) == null) return NotFound(new { message = "Category not found" });
            var name = body.Name.Trim();
            if (name.Length == 0) return BadRequest(new { message = "Please give the category a name." });
            _repository.UpdateCategory(new CalendarCategory { Id = id, Name = Truncate(name, CalendarLimits.CategoryNameLength), Colour = body.Colour.ToLowerInvariant(), SortOrder = body.SortOrder });
            return NoContent();
        }

        /// <summary>Deletes a category. Its events stay, uncategorised.</summary>
        [HttpDelete("categories/{id:int}")]
        public IActionResult DeleteCategory(int id)
        {
            if (!CalendarAccess.CanManage(Viewer.IsAdmin)) return NotAllowed("Only administrators can manage categories.");
            if (_repository.GetCategory(id) == null) return NotFound(new { message = "Category not found" });
            _repository.DeleteCategory(id);
            return NoContent();
        }

        [HttpPut("settings")]
        public IActionResult SaveSettings(SaveSettingsRequest body)
        {
            if (!CalendarAccess.CanManage(Viewer.IsAdmin)) return NotAllowed("Only administrators can change the calendar's settings.");
            if (body.WhoCanPost is not PostingPolicy policy || !Enum.IsDefined(policy))
                return BadRequest(new { message = "Please choose who can add public events." });
            if (!CalendarMod.IsAllowedFirstDay(body.FirstDayOfWeek))
                return BadRequest(new { message = "The week can start on Monday or Sunday." });
            _repository.SaveSettings(new CalendarSettings { GuestsCanView = body.GuestsCanView, WhoCanPost = policy, FirstDayOfWeek = body.FirstDayOfWeek, ShowBirthdays = body.ShowBirthdays });
            return NoContent();
        }

        // ================= Helpers =================

        private readonly record struct ViewerInfo(int? UserId, bool IsAdmin, bool IsStaff);

        /// <summary>The viewer's id (null for guests), and whether they're an Administrator or staff (Administrator or Moderator).</summary>
        private ViewerInfo Viewer
        {
            get
            {
                var signedIn = int.TryParse(User.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var id) && id > 0;
                if (!signedIn) return new ViewerInfo(null, false, false);
                var isAdmin = User.IsInRole("Administrator");
                return new ViewerInfo(id, isAdmin, isAdmin || User.IsInRole("Moderator"));
            }
        }

        /// <summary>Every visible occurrence overlapping [fromLocal, toLocal), earliest first.</summary>
        private List<EventOccurrence> Expand(DateTime fromLocal, DateTime toLocal, int? viewerId, int? categoryId, bool fillRsvps = true)
        {
            var reach = CalendarLimits.MaxDuration;
            var candidates = _repository.GetCandidates(
                Clock.ToUtc(fromLocal) - reach, Clock.ToUtc(toLocal), (fromLocal - reach).Date, viewerId, categoryId);

            var occurrences = new List<EventOccurrence>();
            foreach (var e in candidates)
            {
                if (!CalendarAccess.CanView(e, viewerId)) continue;
                Clock.Localise(e);
                occurrences.AddRange(RecurrenceRules.StartsBetween(e, fromLocal, toLocal).Select(start => Clock.Occurrence(e, start)));
            }

            occurrences = occurrences.OrderBy(o => o.StartsAt).ThenBy(o => o.Event.Id).ToList();
            if (fillRsvps) FillRsvps(occurrences, viewerId);
            return occurrences;
        }

        /// <summary>Fills in answer counts (for events taking RSVPs) and the viewer's own answers.</summary>
        private void FillRsvps(List<EventOccurrence> occurrences, int? viewerId)
        {
            var withRsvps = occurrences.Where(o => CalendarAccess.TakesRsvps(o.Event)).ToList();
            if (withRsvps.Count == 0) return;

            var ids = withRsvps.Select(o => o.Event.Id).Distinct().ToList();
            var from = withRsvps.Min(o => o.Date);
            var to = withRsvps.Max(o => o.Date);

            var counts = _repository.GetRsvpCounts(ids, from, to)
                .ToDictionary(c => (c.EventId, c.OccurrenceDate.Date, c.Status), c => c.Count);
            var own = viewerId is int userId
                ? _repository.GetUserRsvps(userId, ids, from, to).ToDictionary(r => (r.EventId, r.OccurrenceDate.Date))
                : new Dictionary<(int, DateTime), EventRsvp>();

            foreach (var o in withRsvps)
            {
                o.GoingCount = counts.GetValueOrDefault((o.Event.Id, o.Date, RsvpStatus.Going));
                o.MaybeCount = counts.GetValueOrDefault((o.Event.Id, o.Date, RsvpStatus.Maybe));
                if (own.TryGetValue((o.Event.Id, o.Date), out var rsvp))
                {
                    o.ViewerRsvp = rsvp.Status;
                    o.ViewerReminderMinutes = rsvp.ReminderMinutes;
                }
            }
        }

        /// <summary>
        /// The member's answers that still point at a real occurrence they can
        /// see, which hasn't ended, soonest first. Answers left on a day an
        /// edited event no longer happens are skipped.
        /// </summary>
        private IEnumerable<EventOccurrence> MyUpcomingRsvps(int userId)
        {
            var rsvps = _repository.GetUserRsvpsFrom(userId, (Clock.LocalNow - CalendarLimits.MaxDuration).Date);
            if (rsvps.Count == 0) return Enumerable.Empty<EventOccurrence>();

            var events = _repository.GetEvents(rsvps.Select(r => r.EventId).Distinct().ToList())
                .Where(e => CalendarAccess.CanView(e, userId) && CalendarAccess.TakesRsvps(e))
                .ToDictionary(e => e.Id, e => Clock.Localise(e));

            var result = new List<EventOccurrence>();
            foreach (var rsvp in rsvps)
            {
                if (!events.TryGetValue(rsvp.EventId, out var e)) continue;
                var start = RecurrenceRules.StartOn(e, rsvp.OccurrenceDate);
                if (start == null) continue;
                var occurrence = Clock.Occurrence(e, start.Value);
                if (Clock.HasEnded(occurrence)) continue;
                occurrence.ViewerRsvp = rsvp.Status;
                occurrence.ViewerReminderMinutes = rsvp.ReminderMinutes;
                result.Add(occurrence);
            }
            return result.OrderBy(o => o.StartsAt).ThenBy(o => o.Event.Id);
        }

        /// <summary>The next occurrence that hasn't ended; failing that, the first.</summary>
        private DateTime NextOrFirstStart(CalendarEvent e)
        {
            var duration = RecurrenceRules.Duration(e);
            var now = Clock.LocalNow;
            foreach (var start in RecurrenceRules.StartsBetween(e, now - duration - TimeSpan.FromDays(1), now.AddDays(CalendarLimits.MaxUpcomingDays * 2)))
            {
                if (!Clock.HasEnded(Clock.Occurrence(e, start))) return start;
            }
            return e.LocalStartsAt;
        }

        /// <summary>
        /// Turns a form into an event (UTC times, filtered text), or explains
        /// what's wrong with it.
        /// </summary>
        private (CalendarEvent? Event, string? Problem) Build(SaveEventRequest body)
        {
            var title = Filter(body.Title, CalendarLimits.TitleLength);
            if (title.Length == 0) return (null, "Please give the event a title.");
            var description = Filter(body.Description ?? string.Empty, CalendarLimits.DescriptionLength);
            var location = Filter(body.Location ?? string.Empty, CalendarLimits.LocationLength);

            if (body.StartDate is not DateTime startDateValue) return (null, "Please give the date it starts.");
            var startDate = startDateValue.Date;
            if (startDate < CalendarLimits.EarliestDate || startDate > CalendarLimits.LatestDate) return (null, "That date is out of range.");
            var endDate = body.EndDate?.Date;
            if (endDate < startDate) return (null, "The event can't end before it starts.");

            DateTime localStart;
            DateTime? localEnd = null;
            if (body.IsAllDay)
            {
                localStart = startDate;
                if (endDate > startDate) localEnd = endDate.Value.AddDays(1);
            }
            else
            {
                if (body.StartTime is not TimeSpan startTime || startTime < TimeSpan.Zero || startTime >= TimeSpan.FromDays(1))
                    return (null, "Please give the time it starts, or make it an all-day event.");
                localStart = startDate + startTime;

                if (body.EndTime is TimeSpan endTime)
                {
                    if (endTime < TimeSpan.Zero || endTime >= TimeSpan.FromDays(1)) return (null, "That end time isn't valid.");
                    localEnd = (endDate ?? startDate) + endTime;
                    // An evening event with only an end time that's earlier (20:00 to 01:00) ends the next day.
                    if (localEnd <= localStart && endDate == null) localEnd = localEnd.Value.AddDays(1);
                    if (localEnd <= localStart) return (null, "The event has to end after it starts.");
                }
                else if (endDate > startDate)
                {
                    return (null, "Please give the time it ends on its last day.");
                }
            }

            if (localEnd - localStart > CalendarLimits.MaxDuration)
                return (null, $"An event can last at most {CalendarLimits.MaxDuration.TotalDays:0} days.");

            if (!Enum.IsDefined(body.Recurrence)) return (null, "Unknown repeat setting.");
            if (!Enum.IsDefined(body.Visibility)) return (null, "Unknown visibility.");
            var recurring = body.Recurrence != RecurrenceFrequency.None;
            var interval = recurring ? body.RecurrenceInterval : 1;
            if (interval < 1 || interval > CalendarLimits.MaxRecurrenceInterval)
                return (null, $"It can repeat every 1 to {CalendarLimits.MaxRecurrenceInterval} days, weeks, months or years.");
            var until = recurring ? body.RecurrenceUntil?.Date : null;
            if (until < startDate) return (null, "The repeats can't stop before the first one.");
            if (until > CalendarLimits.LatestDate) return (null, "That date is out of range.");

            if (body.CategoryId is int categoryId && _repository.GetCategory(categoryId) == null)
                return (null, "That category doesn't exist any more. Please pick another.");

            var isPublic = body.Visibility == EventVisibility.Public;
            var allowRsvp = isPublic && body.AllowRsvp;
            var capacity = allowRsvp ? body.Capacity : null;
            if (capacity is < 1 or > CalendarLimits.MaxCapacity)
                return (null, $"The number of places must be between 1 and {CalendarLimits.MaxCapacity:N0}, or left blank.");

            return (new CalendarEvent
            {
                Title = title,
                Description = description,
                Location = location,
                StartsAt = Clock.ToUtc(localStart),
                EndsAt = localEnd.HasValue ? Clock.ToUtc(localEnd.Value) : null,
                IsAllDay = body.IsAllDay,
                CategoryId = body.CategoryId,
                Visibility = body.Visibility,
                AllowRsvp = allowRsvp,
                Capacity = capacity,
                Recurrence = body.Recurrence,
                RecurrenceInterval = interval,
                RecurrenceUntil = until
            }, null);
        }

        private string Filter(string text, int maxLength) =>
            Truncate(WordFilterApplier.Apply(text.Trim(), _wordFilters.GetAll()).Trim(), maxLength);

        private static string Truncate(string text, int maxLength) => text.Length > maxLength ? text[..maxLength] : text;

        private NotFoundObjectResult EventNotFound() => NotFound(new { message = "Event not found" });

        private ObjectResult SignInRequired() => new(new { message = GuestsNotAllowed }) { StatusCode = StatusCodes.Status401Unauthorized };

        private static ObjectResult NotAllowed(string message) =>
            new(new { message }) { StatusCode = StatusCodes.Status403Forbidden };
    }
}
