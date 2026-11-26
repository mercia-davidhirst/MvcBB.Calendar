using System.Globalization;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using MvcBB.ModKit;

namespace MvcBB.Calendar.App
{
    /// <summary>
    /// The calendar's pages. Reading works for guests only when an
    /// Administrator has allowed it (the API decides and answers 401
    /// otherwise, and guests are sent to log in); adding, editing and
    /// answering need a signed-in member. The API makes every permission
    /// decision; the flags it returns (EventPermissionsDto, CalendarInfoDto)
    /// only decide which buttons to show.
    /// </summary>
    [Mod(CalendarAppMod.ModId)]
    [Authorize]
    public class CalendarController : Controller
    {
        private const int GridDays = 42;

        private readonly ICalendarService _service;
        private readonly CalendarRateLimiter _rateLimiter;

        public CalendarController(ICalendarService service, CalendarRateLimiter rateLimiter)
        {
            _service = service;
            _rateLimiter = rateLimiter;
        }

        // ================= Browsing =================

        /// <summary>A month: a grid on wide screens, a list of days on narrow ones.</summary>
        [AllowAnonymous]
        public async Task<IActionResult> Index(int? year, int? month, int? category)
        {
            var info = await _service.GetInfoAsync();
            var today = info.Today == default ? DateTime.Today : info.Today;
            var y = Math.Clamp(year ?? today.Year, 2000, 2100);
            var m = Math.Clamp(month ?? today.Month, 1, 12);
            var first = new DateTime(y, m, 1);
            var offset = ((int)first.DayOfWeek - (int)info.Settings.FirstDayOfWeek + 7) % 7;
            var gridStart = first.AddDays(-offset);
            var categoryId = category is int c && info.Categories.Any(x => x.Id == c) ? c : (int?)null;

            var model = new MonthPageModel
            {
                Year = y,
                Month = m,
                CategoryId = categoryId,
                Info = info,
                GridStart = gridStart,
                Formats = await _service.GetSiteFormatsAsync(),
                SignedIn = CurrentUserId.HasValue,
                Occurrences = await _service.GetOccurrencesAsync(gridStart, gridStart.AddDays(GridDays), categoryId),
                // Birthdays aren't in a category, so a category filter hides them.
                Birthdays = categoryId == null && info.Settings.ShowBirthdays
                    ? await _service.GetBirthdaysAsync(gridStart, gridStart.AddDays(GridDays))
                    : new List<MemberBirthdayDto>()
            };
            return View(model);
        }

        /// <summary>One occurrence of an event (the next one, without a date).</summary>
        [AllowAnonymous]
        public async Task<IActionResult> Event(int id, string? date)
        {
            var details = await _service.GetEventAsync(id, ParseDate(date));
            if (details == null) return NotFound();

            ViewBag.Smilies = await _service.GetSmiliesAsync();
            return View(new EventPageModel
            {
                Details = details,
                Formats = await _service.GetSiteFormatsAsync(),
                SignedIn = CurrentUserId.HasValue
            });
        }

        /// <summary>One occurrence as an .ics file, for the member's own calendar app.</summary>
        [AllowAnonymous]
        public async Task<IActionResult> Ics(int id, string? date)
        {
            var details = await _service.GetEventAsync(id, ParseDate(date));
            if (details == null) return NotFound();

            var occurrence = details.Occurrence;
            var url = Url.Action(nameof(Event), "Calendar", new { id, date = occurrence.DateKey }, Request.Scheme) ?? string.Empty;
            var ics = IcsWriter.Write(occurrence, url, Request.Host.Host, DateTime.UtcNow);
            return File(Encoding.UTF8.GetBytes(ics), "text/calendar; charset=utf-8", IcsWriter.FileName(occurrence));
        }

        /// <summary>What the member has said they'll go to, and the events they added.</summary>
        public async Task<IActionResult> Mine()
        {
            var model = new MinePageModel { Formats = await _service.GetSiteFormatsAsync() };
            try
            {
                model.Rsvps = await _service.GetMyRsvpsAsync();
                model.Created = await _service.GetMyEventsAsync();
            }
            catch (CalendarServiceException ex) when (!ex.SignInRequired)
            {
                TempData["Error"] = ex.Message;
            }
            return View(model);
        }

        // ================= Adding and editing =================

        [HttpGet]
        public async Task<IActionResult> Create(string? date)
        {
            var info = await _service.GetInfoAsync();
            var form = new EventFormModel
            {
                StartDate = ParseDate(date) ?? info.Today,
                StartTime = new TimeSpan(20, 0, 0),
                IsPrivate = !info.CanPostPublic
            };
            return await FormAsync(form, info);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create([Bind(Prefix = "Form")] EventFormModel form)
        {
            form.Id = null;
            if (!ModelState.IsValid) return await FormAsync(form);
            if (CurrentUserId is not int userId || !_rateLimiter.TryAcquire(userId))
            {
                ModelState.AddModelError(string.Empty, "You've added a lot of events in a short time. Please wait a few minutes and try again.");
                return await FormAsync(form);
            }

            try
            {
                var created = await _service.CreateEventAsync(form);
                TempData["Success"] = created.Visibility == EventVisibility.Private
                    ? "Your private event is on the calendar. Only you can see it."
                    : "Your event is on the calendar.";
                return RedirectToAction(nameof(Event), new { id = created.Id });
            }
            catch (CalendarServiceException ex) when (!ex.SignInRequired)
            {
                ModelState.AddModelError(string.Empty, ex.Message);
                return await FormAsync(form);
            }
        }

        [HttpGet]
        public async Task<IActionResult> Edit(int id)
        {
            var details = await _service.GetEventAsync(id, null);
            if (details == null) return NotFound();
            if (!details.Permissions.CanEdit)
            {
                TempData["Error"] = "You can't edit this event.";
                return RedirectToAction(nameof(Event), new { id });
            }
            return await FormAsync(EventFormModel.From(details.Occurrence.Event));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(int id, [Bind(Prefix = "Form")] EventFormModel form)
        {
            form.Id = id;
            if (!ModelState.IsValid) return await FormAsync(form);

            try
            {
                await _service.UpdateEventAsync(id, form);
                TempData["Success"] = "Event saved.";
                return RedirectToAction(nameof(Event), new { id });
            }
            catch (CalendarServiceException ex) when (!ex.SignInRequired && !ex.NotFound)
            {
                ModelState.AddModelError(string.Empty, ex.Message);
                return await FormAsync(form);
            }
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Delete(int id)
        {
            try
            {
                await _service.DeleteEventAsync(id);
                TempData["Success"] = "Event deleted.";
                return RedirectToAction(nameof(Index));
            }
            catch (CalendarServiceException ex) when (!ex.SignInRequired)
            {
                TempData["Error"] = ex.Message;
                return ex.NotFound ? RedirectToAction(nameof(Index)) : RedirectToAction(nameof(Event), new { id });
            }
        }

        // ================= RSVPs and reminders =================

        /// <summary>
        /// Sets the member's answer for one occurrence. <paramref name="status"/>
        /// is "Going", "Maybe", or empty to take the answer back.
        /// </summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Rsvp(int id, string? date, string? status, int? reminderMinutes, string? returnTo)
        {
            var day = ParseDate(date);
            if (day == null) return BadRequest();

            RsvpStatus? answer = Enum.TryParse<RsvpStatus>(status, ignoreCase: true, out var parsed) && Enum.IsDefined(parsed) ? parsed : null;
            try
            {
                await _service.SetRsvpAsync(id, day.Value, answer, answer == null ? null : reminderMinutes);
                TempData["Success"] = answer switch
                {
                    RsvpStatus.Going => "You're going." + (reminderMinutes is int m ? $" We'll remind you {CalendarDisplay.Reminder(m)}." : string.Empty),
                    RsvpStatus.Maybe => "You might go." + (reminderMinutes is int m2 ? $" We'll remind you {CalendarDisplay.Reminder(m2)}." : string.Empty),
                    _ => "Your RSVP was taken back."
                };
            }
            catch (CalendarServiceException ex) when (!ex.SignInRequired)
            {
                TempData["Error"] = ex.Message;
                if (ex.NotFound) return RedirectToAction(nameof(Index));
            }

            return returnTo == "mine"
                ? RedirectToAction(nameof(Mine))
                : Redirect(Url.Action(nameof(Event), new { id, date = day.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) }) + "#rsvp");
        }

        /// <summary>
        /// The member's due reminders and how many of their events start in the
        /// next day. Polled by calendar-reminders.js for the navbar badge and
        /// reminder toasts.
        /// </summary>
        [HttpGet]
        public async Task<IActionResult> Reminders()
        {
            try
            {
                var summary = await _service.GetRemindersAsync();
                var formats = await _service.GetSiteFormatsAsync();
                return Json(new
                {
                    nextDayCount = summary.NextDayCount,
                    due = summary.Due.Select(o => new
                    {
                        key = $"{o.Event.Id}:{o.DateKey}",
                        title = o.Event.Title,
                        when = CalendarDisplay.When(o, formats, includeDate: true),
                        url = Url.Action(nameof(Event), new { id = o.Event.Id, date = o.DateKey })
                    })
                });
            }
            catch (CalendarServiceException)
            {
                // An error status, not an empty list: the script skips this tick.
                return StatusCode(503);
            }
        }

        // ================= Helpers =================

        /// <summary>
        /// Any API failure an action didn't handle itself: guests the calendar
        /// isn't open to are sent to log in; anything else becomes a message on
        /// the calendar rather than an error page.
        /// </summary>
        public override void OnActionExecuted(ActionExecutedContext context)
        {
            if (context.Exception is CalendarServiceException ex && !context.ExceptionHandled)
            {
                if (ex.SignInRequired && User.Identity?.IsAuthenticated != true)
                {
                    context.Result = Challenge();
                }
                else
                {
                    TempData["Error"] = ex.Message;
                    context.Result = context.ActionDescriptor.RouteValues["action"] == nameof(Index)
                        ? Redirect("~/")
                        : RedirectToAction(nameof(Index));
                }
                context.ExceptionHandled = true;
            }
            base.OnActionExecuted(context);
        }

        private async Task<IActionResult> FormAsync(EventFormModel form, CalendarInfoDto? info = null)
        {
            ViewBag.Smilies = await _service.GetSmiliesAsync();
            return View("EventForm", new EventFormPageModel { Form = form, Info = info ?? await _service.GetInfoAsync() });
        }

        internal static DateTime? ParseDate(string? date) =>
            DateTime.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
                && parsed.Year is >= 2000 and <= 2100
                ? parsed
                : null;

        private int? CurrentUserId =>
            int.TryParse(User.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var id) ? id : null;
    }
}
