using System.ComponentModel.DataAnnotations;

namespace MvcBB.Calendar.Api
{
    /// <summary>Size limits shared by the API's validation and the database columns.</summary>
    public static class CalendarLimits
    {
        public const int TitleLength = 200;
        public const int DescriptionLength = 4000;
        public const int LocationLength = 200;
        public const int CategoryNameLength = 50;
        public const int MaxRecurrenceInterval = 99;
        public const int MaxCapacity = 100_000;

        /// <summary>The longest one occurrence can last.</summary>
        public static readonly TimeSpan MaxDuration = TimeSpan.FromDays(31);

        /// <summary>The widest date range one occurrences query can ask for (a month grid is 42 days).</summary>
        public const int MaxRangeDays = 62;

        public const int MaxUpcomingDays = 366;

        /// <summary>The reminder choices a member can pick, in minutes before the start.</summary>
        public static readonly IReadOnlyList<int> ReminderMinutes = new[] { 15, 60, 1440 };

        public static readonly DateTime EarliestDate = new(2000, 1, 1);
        public static readonly DateTime LatestDate = new(2100, 12, 31);
    }

    /// <summary>
    /// A new or edited event. Dates and times are wall-clock times in the
    /// forum's time zone, as the member typed them; the API converts them.
    /// </summary>
    public class SaveEventRequest
    {
        [Required, StringLength(CalendarLimits.TitleLength, MinimumLength = 1)]
        public string Title { get; set; } = string.Empty;

        [StringLength(CalendarLimits.DescriptionLength)]
        public string? Description { get; set; }

        [StringLength(CalendarLimits.LocationLength)]
        public string? Location { get; set; }

        /// <summary>The (first) day it happens. Only the date part is used.</summary>
        [Required]
        public DateTime? StartDate { get; set; }

        /// <summary>The start time. Required unless <see cref="IsAllDay"/>.</summary>
        public TimeSpan? StartTime { get; set; }

        /// <summary>The last day, for an event spanning days. Optional.</summary>
        public DateTime? EndDate { get; set; }

        /// <summary>The end time. Optional; ignored for all-day events.</summary>
        public TimeSpan? EndTime { get; set; }

        public bool IsAllDay { get; set; }

        public int? CategoryId { get; set; }

        public EventVisibility Visibility { get; set; }

        public bool AllowRsvp { get; set; }

        public int? Capacity { get; set; }

        public RecurrenceFrequency Recurrence { get; set; }

        public int RecurrenceInterval { get; set; } = 1;

        public DateTime? RecurrenceUntil { get; set; }
    }

    public class SetRsvpRequest
    {
        /// <summary>The occurrence's date (forum time).</summary>
        [Required]
        public DateTime? Date { get; set; }

        /// <summary>The answer, or null to take it back.</summary>
        public RsvpStatus? Status { get; set; }

        /// <summary>Minutes before the start to remind the member (one of CalendarLimits.ReminderMinutes), or null.</summary>
        public int? ReminderMinutes { get; set; }
    }

    public class SaveCategoryRequest
    {
        [Required, StringLength(CalendarLimits.CategoryNameLength, MinimumLength = 1)]
        public string Name { get; set; } = string.Empty;

        [Required, RegularExpression("^#[0-9a-fA-F]{6}$", ErrorMessage = "Please pick a colour.")]
        public string Colour { get; set; } = "#0d6efd";

        public int SortOrder { get; set; }
    }

    public class SaveSettingsRequest
    {
        public bool GuestsCanView { get; set; }

        [Required]
        public PostingPolicy? WhoCanPost { get; set; }

        /// <summary>Monday or Sunday.</summary>
        public DayOfWeek FirstDayOfWeek { get; set; } = DayOfWeek.Monday;

        /// <summary>Whether members' birthdays (from their profiles) show on the calendar. On by default.</summary>
        public bool ShowBirthdays { get; set; } = true;
    }
}
