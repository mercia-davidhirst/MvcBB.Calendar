namespace MvcBB.Calendar.Api
{
    // Every number below is stored in the database, so it never changes.

    /// <summary>Who can see an event.</summary>
    public enum EventVisibility
    {
        /// <summary>Everyone who can see the calendar.</summary>
        Public = 0,

        /// <summary>Only its author: a personal reminder. No RSVPs.</summary>
        Private = 1
    }

    /// <summary>How an event repeats. Every repeat keeps the first one's wall-clock time and length.</summary>
    public enum RecurrenceFrequency
    {
        None = 0,
        Daily = 1,
        Weekly = 2,
        /// <summary>Same day of the month; in shorter months, the last day.</summary>
        Monthly = 3,
        /// <summary>Same date; 29 February falls on the 28th in other years.</summary>
        Yearly = 4
    }

    /// <summary>A member's answer to an event.</summary>
    public enum RsvpStatus
    {
        Going = 1,
        Maybe = 2
    }

    /// <summary>Who can add public events (Administrators choose).</summary>
    public enum PostingPolicy
    {
        /// <summary>Every signed-in member.</summary>
        Members = 0,

        /// <summary>Moderators and Administrators only. Members can still add private events.</summary>
        Staff = 1
    }

    /// <summary>
    /// An event as stored. Times are UTC; the API also fills in the forum's
    /// wall-clock times (<see cref="LocalStartsAt"/>, <see cref="LocalEndsAt"/>)
    /// for display, so the App never has to convert.
    /// </summary>
    public class CalendarEvent
    {
        public int Id { get; set; }
        public int AuthorUserId { get; set; }

        /// <summary>Joined from core's Users table on read.</summary>
        public string AuthorUsername { get; set; } = string.Empty;

        public string Title { get; set; } = string.Empty;

        /// <summary>BBCode, rendered by core's encoding renderer.</summary>
        public string Description { get; set; } = string.Empty;

        /// <summary>Free text: a place, an address, "Online", a stream link's name. May be empty.</summary>
        public string Location { get; set; } = string.Empty;

        /// <summary>The first (or only) occurrence's start, UTC. For an all-day event, the forum's midnight.</summary>
        public DateTime StartsAt { get; set; }

        /// <summary>The first occurrence's end, UTC, or null when only a start was given.</summary>
        public DateTime? EndsAt { get; set; }

        public bool IsAllDay { get; set; }

        public int? CategoryId { get; set; }

        /// <summary>Joined from the categories table on read; empty when uncategorised.</summary>
        public string CategoryName { get; set; } = string.Empty;

        public string CategoryColour { get; set; } = string.Empty;

        public EventVisibility Visibility { get; set; }

        public bool AllowRsvp { get; set; }

        /// <summary>The most members who can say they're going to each occurrence, or null for no limit.</summary>
        public int? Capacity { get; set; }

        public RecurrenceFrequency Recurrence { get; set; }

        /// <summary>Every how many days, weeks, months or years. 1 when not recurring.</summary>
        public int RecurrenceInterval { get; set; } = 1;

        /// <summary>The last date (forum time, date only) an occurrence can fall on, or null for no end.</summary>
        public DateTime? RecurrenceUntil { get; set; }

        public DateTime CreatedAt { get; set; }
        public DateTime UpdatedAt { get; set; }

        // Filled in by the API for display, in the forum's time zone.
        public DateTime LocalStartsAt { get; set; }
        public DateTime? LocalEndsAt { get; set; }
    }

    /// <summary>A colour-coded kind of event, managed by Administrators.</summary>
    public class CalendarCategory
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;

        /// <summary>"#rrggbb".</summary>
        public string Colour { get; set; } = string.Empty;

        public int SortOrder { get; set; }

        /// <summary>How many events use it. Computed on read.</summary>
        public int EventCount { get; set; }
    }

    public class CalendarSettings
    {
        /// <summary>Whether visitors who aren't signed in can see public events. Off by default.</summary>
        public bool GuestsCanView { get; set; }

        public PostingPolicy WhoCanPost { get; set; } = PostingPolicy.Members;

        /// <summary>The first column of the month grid: Monday (the default) or Sunday.</summary>
        public DayOfWeek FirstDayOfWeek { get; set; } = DayOfWeek.Monday;

        /// <summary>Whether members' birthdays (from their profiles) show on the calendar. On by default.</summary>
        public bool ShowBirthdays { get; set; } = true;
    }

    /// <summary>One stored RSVP.</summary>
    public class EventRsvp
    {
        public int EventId { get; set; }

        /// <summary>The occurrence's date in forum time (date only).</summary>
        public DateTime OccurrenceDate { get; set; }

        public int UserId { get; set; }
        public string Username { get; set; } = string.Empty;
        public RsvpStatus Status { get; set; }

        /// <summary>Minutes before the start to remind the member, or null for no reminder.</summary>
        public int? ReminderMinutes { get; set; }

        public DateTime CreatedAt { get; set; }
    }

    /// <summary>How many members gave each answer for one occurrence.</summary>
    public class RsvpCount
    {
        public int EventId { get; set; }
        public DateTime OccurrenceDate { get; set; }
        public RsvpStatus Status { get; set; }
        public int Count { get; set; }
    }

    /// <summary>
    /// One occurrence of an event: the event itself for a one-off, or one of
    /// its repeats. <see cref="Date"/> (forum time) identifies it, for RSVPs.
    /// </summary>
    public class EventOccurrence
    {
        public CalendarEvent Event { get; set; } = new();

        /// <summary>The day it starts, forum time (date only).</summary>
        public DateTime Date { get; set; }

        public DateTime StartsAt { get; set; }
        public DateTime? EndsAt { get; set; }
        public DateTime LocalStartsAt { get; set; }
        public DateTime? LocalEndsAt { get; set; }

        public int GoingCount { get; set; }
        public int MaybeCount { get; set; }

        /// <summary>The viewer's own answer, if any.</summary>
        public RsvpStatus? ViewerRsvp { get; set; }

        public int? ViewerReminderMinutes { get; set; }
    }

    /// <summary>What the viewer may do with an event (worked out by <see cref="CalendarAccess"/>).</summary>
    public class EventPermissions
    {
        public bool IsAuthor { get; set; }
        public bool CanEdit { get; set; }
        public bool CanDelete { get; set; }
        public bool CanRsvp { get; set; }

        /// <summary>The occurrence is full, so "Going" is closed (Maybe still works).</summary>
        public bool IsFull { get; set; }

        /// <summary>The occurrence has ended (or, with no end time, started).</summary>
        public bool HasEnded { get; set; }
    }

    public class EventDetails
    {
        public EventOccurrence Occurrence { get; set; } = new();

        /// <summary>Who's going, then who might, earliest answer first.</summary>
        public IReadOnlyList<EventRsvp> Attendees { get; set; } = Array.Empty<EventRsvp>();

        /// <summary>The next few occurrences after this one, for a repeating event.</summary>
        public IReadOnlyList<EventOccurrence> NextOccurrences { get; set; } = Array.Empty<EventOccurrence>();

        public EventPermissions Permissions { get; set; } = new();
    }

    /// <summary>The navbar's and toasts' reminder data for one member.</summary>
    public class ReminderSummary
    {
        /// <summary>Occurrences whose reminder time has come and that haven't started yet.</summary>
        public IReadOnlyList<EventOccurrence> Due { get; set; } = Array.Empty<EventOccurrence>();

        /// <summary>How many occurrences the member is going to (or might) in the next 24 hours.</summary>
        public int NextDayCount { get; set; }
    }

    /// <summary>Calendar-wide facts the App needs on most pages.</summary>
    public class CalendarInfo
    {
        public CalendarSettings Settings { get; set; } = new();
        public IReadOnlyList<CalendarCategory> Categories { get; set; } = Array.Empty<CalendarCategory>();

        /// <summary>The forum's date today, for highlighting it.</summary>
        public DateTime Today { get; set; }

        /// <summary>The forum's date and time as the info was read, so callers can expire caches at the forum's midnight.</summary>
        public DateTime Now { get; set; }

        /// <summary>Whether the viewer may add public events.</summary>
        public bool CanPostPublic { get; set; }

        /// <summary>Whether the viewer may add events at all (signed in).</summary>
        public bool CanPost { get; set; }
    }
}

namespace MvcBB.Calendar.Api
{
    /// <summary>A member's birthday as stored on their core profile (year optional).</summary>
    public class MemberBirthdayRow
    {
        public int UserId { get; set; }
        public string Username { get; set; } = string.Empty;
        public int Day { get; set; }
        public int Month { get; set; }
        public int? Year { get; set; }
    }

    /// <summary>One member's birthday on one forum date.</summary>
    public class MemberBirthday
    {
        public int UserId { get; set; }
        public string Username { get; set; } = string.Empty;

        /// <summary>The forum date it falls on (29 February falls on the 28th in other years).</summary>
        public DateTime Date { get; set; }

        /// <summary>The age they turn, or null when they didn't give a birth year.</summary>
        public int? AgeTurning { get; set; }
    }
}
