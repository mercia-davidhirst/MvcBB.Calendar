using System.ComponentModel.DataAnnotations;
using System.Globalization;

namespace MvcBB.Calendar.App
{
    // Mirrors the shapes returned/accepted by MvcBB.Calendar.Api - duplicated
    // rather than shared, since a mod's two tiers share nothing beyond
    // MvcBB.ModKit and MvcBB.Shared. Enum numbers must match the API's.

    /// <summary>Size limits. Must match the API's CalendarLimits.</summary>
    public static class CalendarLimits
    {
        public const int TitleLength = 200;
        public const int DescriptionLength = 4000;
        public const int LocationLength = 200;
        public const int CategoryNameLength = 50;
        public const int MaxRecurrenceInterval = 99;
        public const int MaxCapacity = 100_000;
    }

    public enum EventVisibility
    {
        Public = 0,
        Private = 1
    }

    public enum RecurrenceFrequency
    {
        None = 0,
        Daily = 1,
        Weekly = 2,
        Monthly = 3,
        Yearly = 4
    }

    public enum RsvpStatus
    {
        Going = 1,
        Maybe = 2
    }

    public enum PostingPolicy
    {
        Members = 0,
        Staff = 1
    }

    public class CalendarEventDto
    {
        public int Id { get; set; }
        public int AuthorUserId { get; set; }
        public string AuthorUsername { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public string Location { get; set; } = string.Empty;
        public DateTime StartsAt { get; set; }
        public DateTime? EndsAt { get; set; }
        public bool IsAllDay { get; set; }
        public int? CategoryId { get; set; }
        public string CategoryName { get; set; } = string.Empty;
        public string CategoryColour { get; set; } = string.Empty;
        public EventVisibility Visibility { get; set; }
        public bool AllowRsvp { get; set; }
        public int? Capacity { get; set; }
        public RecurrenceFrequency Recurrence { get; set; }
        public int RecurrenceInterval { get; set; } = 1;
        public DateTime? RecurrenceUntil { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime UpdatedAt { get; set; }
        public DateTime LocalStartsAt { get; set; }
        public DateTime? LocalEndsAt { get; set; }

        public bool IsPrivate => Visibility == EventVisibility.Private;
        public bool TakesRsvps => Visibility == EventVisibility.Public && AllowRsvp;
    }

    public class CalendarCategoryDto
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public string Colour { get; set; } = string.Empty;
        public int SortOrder { get; set; }
        public int EventCount { get; set; }
    }

    public class CalendarSettingsDto
    {
        public bool GuestsCanView { get; set; }
        public PostingPolicy WhoCanPost { get; set; }
        public DayOfWeek FirstDayOfWeek { get; set; } = DayOfWeek.Monday;
        public bool ShowBirthdays { get; set; } = true;
    }

    public class CalendarInfoDto
    {
        public CalendarSettingsDto Settings { get; set; } = new();
        public List<CalendarCategoryDto> Categories { get; set; } = new();
        public DateTime Today { get; set; }
        /// <summary>The forum's date and time when the info was read (used to expire caches at the forum's midnight).</summary>
        public DateTime Now { get; set; }
        public bool CanPostPublic { get; set; }
        public bool CanPost { get; set; }
    }

    public class EventRsvpDto
    {
        public int EventId { get; set; }
        public DateTime OccurrenceDate { get; set; }
        public int UserId { get; set; }
        public string Username { get; set; } = string.Empty;
        public RsvpStatus Status { get; set; }
        public int? ReminderMinutes { get; set; }
        public DateTime CreatedAt { get; set; }
    }

    public class EventOccurrenceDto
    {
        public CalendarEventDto Event { get; set; } = new();
        public DateTime Date { get; set; }
        public DateTime StartsAt { get; set; }
        public DateTime? EndsAt { get; set; }
        public DateTime LocalStartsAt { get; set; }
        public DateTime? LocalEndsAt { get; set; }
        public int GoingCount { get; set; }
        public int MaybeCount { get; set; }
        public RsvpStatus? ViewerRsvp { get; set; }
        public int? ViewerReminderMinutes { get; set; }

        /// <summary>The occurrence's date as it appears in links (yyyy-MM-dd).</summary>
        public string DateKey => Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        /// <summary>
        /// Every forum date the occurrence touches, for the month grid. An end
        /// exactly at midnight doesn't count that day (an all-day event ending
        /// at the next midnight is one day).
        /// </summary>
        public IEnumerable<DateTime> Days()
        {
            var first = LocalStartsAt.Date;
            var last = LocalEndsAt is DateTime end && end > LocalStartsAt ? end.AddTicks(-1).Date : first;
            for (var day = first; day <= last; day = day.AddDays(1))
                yield return day;
        }
    }

    public class EventPermissionsDto
    {
        public bool IsAuthor { get; set; }
        public bool CanEdit { get; set; }
        public bool CanDelete { get; set; }
        public bool CanRsvp { get; set; }
        public bool IsFull { get; set; }
        public bool HasEnded { get; set; }
    }

    public class EventDetailsDto
    {
        public EventOccurrenceDto Occurrence { get; set; } = new();
        public List<EventRsvpDto> Attendees { get; set; } = new();
        public List<EventOccurrenceDto> NextOccurrences { get; set; } = new();
        public EventPermissionsDto Permissions { get; set; } = new();
    }

    public class ReminderSummaryDto
    {
        public List<EventOccurrenceDto> Due { get; set; } = new();
        public int NextDayCount { get; set; }
    }

    public class RsvpResultDto
    {
        public RsvpStatus? Status { get; set; }
        public int? ReminderMinutes { get; set; }
        public int GoingCount { get; set; }
        public int MaybeCount { get; set; }
    }

    /// <summary>
    /// The site's own date and time formats (core's Admin &gt; Settings), so
    /// the calendar shows times the way every other page does.
    /// </summary>
    public sealed record SiteFormats(string DateFormat, string TimeFormat)
    {
        public static readonly SiteFormats Default = new("dd/MM/yyyy", "HH:mm");
    }

    /// <summary>How the calendar writes dates, times and choices.</summary>
    public static class CalendarDisplay
    {
        public static readonly IReadOnlyList<int> ReminderMinutes = new[] { 15, 60, 1440 };

        public static string Reminder(int minutes) => minutes switch
        {
            15 => "15 minutes before",
            60 => "1 hour before",
            1440 => "1 day before",
            _ => minutes + " minutes before"
        };

        public static string Rsvp(RsvpStatus status) => status == RsvpStatus.Going ? "Going" : "Maybe";

        /// <summary>"Every week", "Every 2 months until 1 March 2027", or empty when it doesn't repeat.</summary>
        public static string Repeats(CalendarEventDto e)
        {
            if (e.Recurrence == RecurrenceFrequency.None) return string.Empty;
            var unit = e.Recurrence switch
            {
                RecurrenceFrequency.Daily => "day",
                RecurrenceFrequency.Weekly => "week",
                RecurrenceFrequency.Monthly => "month",
                RecurrenceFrequency.Yearly => "year",
                _ => "time"
            };
            var text = e.RecurrenceInterval <= 1 ? "Every " + unit : $"Every {e.RecurrenceInterval} {unit}s";
            if (e.Recurrence == RecurrenceFrequency.Weekly) text += " on " + e.LocalStartsAt.ToString("dddd", CultureInfo.InvariantCulture);
            if (e.RecurrenceUntil is DateTime until) text += " until " + until.ToString("d MMMM yyyy", CultureInfo.InvariantCulture);
            return text;
        }

        public static string Time(DateTime local, SiteFormats formats) => local.ToString(formats.TimeFormat, CultureInfo.InvariantCulture);

        public static string LongDate(DateTime local) => local.ToString("dddd d MMMM yyyy", CultureInfo.InvariantCulture);

        public static string ShortDate(DateTime local) => local.ToString("ddd d MMM", CultureInfo.InvariantCulture);

        /// <summary>The occurrence's time span: "All day", "20:00", "20:00 - 22:30", or across days "Fri 4 Dec 20:00 - Sat 5 Dec 02:00".</summary>
        public static string When(EventOccurrenceDto o, SiteFormats formats, bool includeDate = false)
        {
            var start = o.LocalStartsAt;
            var end = o.LocalEndsAt;
            if (o.Event.IsAllDay)
            {
                var lastDay = end is DateTime e && e > start ? e.AddTicks(-1).Date : start.Date;
                if (lastDay > start.Date) return $"{ShortDate(start)} - {ShortDate(lastDay)}";
                return includeDate ? ShortDate(start) + ", all day" : "All day";
            }

            var startText = (includeDate ? ShortDate(start) + " " : string.Empty) + Time(start, formats);
            if (end is not DateTime endValue) return startText;
            if (endValue.Date == start.Date) return $"{startText} - {Time(endValue, formats)}";
            return $"{(includeDate ? startText : ShortDate(start) + " " + Time(start, formats))} - {ShortDate(endValue)} {Time(endValue, formats)}";
        }

        /// <summary>A category colour safe to put in a style attribute, or the default.</summary>
        public static string Colour(string? colour) =>
            colour is { Length: 7 } && colour[0] == '#' && colour.Skip(1).All(Uri.IsHexDigit) ? colour : "#6c757d";

        /// <summary>Black or white text, whichever reads better on the colour.</summary>
        public static string TextOn(string? colour)
        {
            var c = Colour(colour);
            var r = Convert.ToInt32(c.Substring(1, 2), 16);
            var g = Convert.ToInt32(c.Substring(3, 2), 16);
            var b = Convert.ToInt32(c.Substring(5, 2), 16);
            return (r * 299 + g * 587 + b * 114) / 1000 >= 150 ? "#000" : "#fff";
        }
    }

    public static class Teaser
    {
        private static readonly System.Text.RegularExpressions.Regex Tags =
            new(@"\[/?[a-zA-Z*]+(=[^\]]*)?\]", System.Text.RegularExpressions.RegexOptions.Compiled);

        /// <summary>The description as plain text (BBCode tags removed), cut to <paramref name="length"/> characters.</summary>
        public static string Of(string bbcode, int length = 140)
        {
            var text = System.Text.RegularExpressions.Regex.Replace(Tags.Replace(bbcode, string.Empty), @"\s+", " ").Trim();
            return text.Length <= length ? text : text[..length].TrimEnd() + "…";
        }
    }

    // ---- Page models ----

    public class MonthPageModel
    {
        public int Year { get; set; }
        public int Month { get; set; }
        public int? CategoryId { get; set; }
        public CalendarInfoDto Info { get; set; } = new();
        public DateTime GridStart { get; set; }
        public List<EventOccurrenceDto> Occurrences { get; set; } = new();
        public List<MemberBirthdayDto> Birthdays { get; set; } = new();
        public SiteFormats Formats { get; set; } = SiteFormats.Default;
        public bool SignedIn { get; set; }

        public DateTime FirstOfMonth => new(Year, Month, 1);

        /// <summary>Members' birthdays on one day, by name.</summary>
        public IEnumerable<MemberBirthdayDto> BirthdaysOn(DateTime day) => Birthdays.Where(b => b.Date.Date == day.Date);

        /// <summary>The occurrences touching one day, earliest first (all-day ones first).</summary>
        public IEnumerable<EventOccurrenceDto> On(DateTime day) =>
            Occurrences.Where(o => o.Days().Contains(day.Date))
                .OrderByDescending(o => o.Event.IsAllDay).ThenBy(o => o.LocalStartsAt).ThenBy(o => o.Event.Id);
    }

    public class EventPageModel
    {
        public EventDetailsDto Details { get; set; } = new();
        public SiteFormats Formats { get; set; } = SiteFormats.Default;
        public bool SignedIn { get; set; }
    }

    public class MinePageModel
    {
        public List<EventOccurrenceDto> Rsvps { get; set; } = new();
        public List<CalendarEventDto> Created { get; set; } = new();
        public SiteFormats Formats { get; set; } = SiteFormats.Default;
    }

    public class AdminPageModel
    {
        public CalendarSettingsDto Settings { get; set; } = new();
        public List<CalendarCategoryDto> Categories { get; set; } = new();
    }

    // ---- Forms ----

    public class EventFormModel : IValidatableObject
    {
        /// <summary>Set when editing.</summary>
        public int? Id { get; set; }

        [Required(ErrorMessage = "Please give the event a title.")]
        [StringLength(CalendarLimits.TitleLength, ErrorMessage = "The title must be 200 characters or fewer.")]
        public string Title { get; set; } = string.Empty;

        [StringLength(CalendarLimits.DescriptionLength, ErrorMessage = "The description must be 4000 characters or fewer.")]
        public string? Description { get; set; }

        [StringLength(CalendarLimits.LocationLength, ErrorMessage = "The location must be 200 characters or fewer.")]
        public string? Location { get; set; }

        [Required(ErrorMessage = "Please give the date it starts.")]
        [DataType(DataType.Date)]
        [Display(Name = "Date")]
        public DateTime? StartDate { get; set; }

        [DataType(DataType.Time)]
        [Display(Name = "Starts at")]
        public TimeSpan? StartTime { get; set; }

        [DataType(DataType.Date)]
        [Display(Name = "Last day")]
        public DateTime? EndDate { get; set; }

        [DataType(DataType.Time)]
        [Display(Name = "Ends at")]
        public TimeSpan? EndTime { get; set; }

        [Display(Name = "All day")]
        public bool IsAllDay { get; set; }

        [Display(Name = "Category")]
        public int? CategoryId { get; set; }

        [Display(Name = "Private (only you can see it)")]
        public bool IsPrivate { get; set; }

        [Display(Name = "Members can RSVP")]
        public bool AllowRsvp { get; set; } = true;

        [Range(1, CalendarLimits.MaxCapacity, ErrorMessage = "The number of places must be at least 1.")]
        [Display(Name = "Places (optional)")]
        public int? Capacity { get; set; }

        [Display(Name = "Repeats")]
        public RecurrenceFrequency Recurrence { get; set; }

        [Range(1, CalendarLimits.MaxRecurrenceInterval, ErrorMessage = "It can repeat every 1 to 99 days, weeks, months or years.")]
        [Display(Name = "Every")]
        public int RecurrenceInterval { get; set; } = 1;

        [DataType(DataType.Date)]
        [Display(Name = "Until (optional)")]
        public DateTime? RecurrenceUntil { get; set; }

        public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
        {
            if (!IsAllDay && StartTime == null)
                yield return new ValidationResult("Please give the time it starts, or tick All day.", new[] { nameof(StartTime) });
            if (EndDate != null && StartDate != null && EndDate < StartDate)
                yield return new ValidationResult("The last day can't be before the first.", new[] { nameof(EndDate) });
        }

        public static EventFormModel From(CalendarEventDto e) => new()
        {
            Id = e.Id,
            Title = e.Title,
            Description = e.Description,
            Location = e.Location,
            StartDate = e.LocalStartsAt.Date,
            StartTime = e.IsAllDay ? null : e.LocalStartsAt.TimeOfDay,
            EndDate = LastDay(e),
            EndTime = !e.IsAllDay && e.LocalEndsAt is DateTime endTime ? endTime.TimeOfDay : null,
            IsAllDay = e.IsAllDay,
            CategoryId = e.CategoryId,
            IsPrivate = e.IsPrivate,
            AllowRsvp = e.AllowRsvp || e.IsPrivate,
            Capacity = e.Capacity,
            Recurrence = e.Recurrence,
            RecurrenceInterval = Math.Max(1, e.RecurrenceInterval),
            RecurrenceUntil = e.RecurrenceUntil
        };

        /// <summary>The event's last day when it spans more than one, otherwise null (the form leaves "Last day" blank).</summary>
        private static DateTime? LastDay(CalendarEventDto e)
        {
            if (e.LocalEndsAt is not DateTime end) return null;
            var last = e.IsAllDay ? end.AddTicks(-1).Date : end.Date;
            return last > e.LocalStartsAt.Date ? last : null;
        }
    }

    public class EventFormPageModel
    {
        public EventFormModel Form { get; set; } = new();
        public CalendarInfoDto Info { get; set; } = new();
    }
}

namespace MvcBB.Calendar.App
{
    /// <summary>One line in a list of occurrences (the month's list, My events, the home card).</summary>
    public sealed record OccurrenceRowModel(EventOccurrenceDto Occurrence, SiteFormats Formats, bool ShowDate);
}

namespace MvcBB.Calendar.App
{
    /// <summary>A member's birthday on one forum date, from their core profile.</summary>
    public class MemberBirthdayDto
    {
        public int UserId { get; set; }
        public string Username { get; set; } = string.Empty;
        public DateTime Date { get; set; }

        /// <summary>The age they turn, or null when they didn't give a birth year.</summary>
        public int? AgeTurning { get; set; }

        /// <summary>"Ada's birthday", or "Ada's 30th birthday".</summary>
        public string Text => AgeTurning is int age
            ? $"{Username}'s {age}{Ordinal(age)} birthday"
            : $"{Username}'s birthday";

        private static string Ordinal(int n) => (n % 100) switch
        {
            11 or 12 or 13 => "th",
            _ => (n % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" }
        };
    }
}

namespace MvcBB.Calendar.App
{
    /// <summary>The home page card: the next few events, and today's birthdays.</summary>
    public sealed record HomeUpcomingModel(List<EventOccurrenceDto> Upcoming, List<MemberBirthdayDto> BirthdaysToday);
}
