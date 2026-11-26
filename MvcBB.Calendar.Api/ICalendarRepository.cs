namespace MvcBB.Calendar.Api
{
    public enum RsvpResult
    {
        Saved,

        /// <summary>"Going" was refused: the occurrence already has as many as its capacity.</summary>
        Full
    }

    /// <summary>
    /// Storage for the calendar. Times are UTC; occurrence dates and
    /// RecurrenceUntil are the forum's dates (date only). Events come back
    /// with their author's username and category joined, but not localised:
    /// the controller does that.
    /// </summary>
    public interface ICalendarRepository
    {
        // ---- Events ----

        CalendarEvent? GetEvent(int id);

        IReadOnlyList<CalendarEvent> GetEvents(IReadOnlyCollection<int> ids);

        /// <summary>
        /// Every event the viewer can see that might have an occurrence
        /// between <paramref name="fromUtc"/> and <paramref name="toUtc"/>:
        /// public ones, plus the viewer's own private ones. Generous (the
        /// caller expands repeats and drops what doesn't overlap).
        /// <paramref name="untilOnOrAfter"/> is the earliest RecurrenceUntil
        /// date a repeating event can have and still count.
        /// </summary>
        IReadOnlyList<CalendarEvent> GetCandidates(DateTime fromUtc, DateTime toUtc, DateTime untilOnOrAfter, int? viewerId, int? categoryId);

        /// <summary>Every event this member added, newest first.</summary>
        IReadOnlyList<CalendarEvent> GetByAuthor(int authorUserId, int max);

        CalendarEvent AddEvent(CalendarEvent calendarEvent);

        /// <summary>
        /// Saves an edit. With <paramref name="moveRsvpsTo"/>, every RSVP on the
        /// event moves to that date (a one-off event that moved day keeps its
        /// answers).
        /// </summary>
        void UpdateEvent(CalendarEvent calendarEvent, DateTime? moveRsvpsTo);

        /// <summary>Deletes the event with its RSVPs.</summary>
        void DeleteEvent(int id);

        // ---- RSVPs ----

        /// <summary>Answer counts for these events' occurrences between two dates (inclusive).</summary>
        IReadOnlyList<RsvpCount> GetRsvpCounts(IReadOnlyCollection<int> eventIds, DateTime fromDate, DateTime toDate);

        /// <summary>The member's own answers to these events between two dates (inclusive).</summary>
        IReadOnlyList<EventRsvp> GetUserRsvps(int userId, IReadOnlyCollection<int> eventIds, DateTime fromDate, DateTime toDate);

        /// <summary>Every answer the member has given for an occurrence on or after <paramref name="fromDate"/>.</summary>
        IReadOnlyList<EventRsvp> GetUserRsvpsFrom(int userId, DateTime fromDate);

        /// <summary>Everyone who answered for one occurrence: Going first, then Maybe, earliest answer first.</summary>
        IReadOnlyList<EventRsvp> GetAttendees(int eventId, DateTime date);

        /// <summary>
        /// Adds or changes the member's answer. With a <paramref name="capacity"/>,
        /// "Going" is refused (Full) if that many others are already going,
        /// checked in the same transaction as the write.
        /// </summary>
        RsvpResult SetRsvp(EventRsvp rsvp, int? capacity);

        void RemoveRsvp(int eventId, DateTime date, int userId);

        // ---- Categories ----

        /// <summary>By sort order, then name.</summary>
        IReadOnlyList<CalendarCategory> GetCategories();

        CalendarCategory? GetCategory(int id);

        CalendarCategory AddCategory(CalendarCategory category);

        void UpdateCategory(CalendarCategory category);

        /// <summary>Deletes the category; its events become uncategorised.</summary>
        void DeleteCategory(int id);

        // ---- Birthdays (core's Users table) ----

        /// <summary>
        /// Members (not anonymized ones) whose profile birthday falls in one of
        /// these months (1 to 12).
        /// </summary>
        IReadOnlyList<MemberBirthdayRow> GetBirthdays(IReadOnlyCollection<int> months);

        // ---- Settings ----

        CalendarSettings GetSettings();

        void SaveSettings(CalendarSettings settings);
    }
}
