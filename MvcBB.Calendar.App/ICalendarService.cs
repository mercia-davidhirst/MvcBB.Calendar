namespace MvcBB.Calendar.App
{
    /// <summary>
    /// Client for MvcBB.Calendar.Api. Calls carry the signed-in member's own
    /// token when there is one; reads also work for guests when the calendar
    /// allows them. Failures the visitor should see come back as
    /// <see cref="CalendarServiceException"/>; reads of something that doesn't
    /// exist return null.
    /// </summary>
    public interface ICalendarService
    {
        Task<CalendarInfoDto> GetInfoAsync();

        /// <summary>Occurrences overlapping the forum dates [from, to).</summary>
        Task<List<EventOccurrenceDto>> GetOccurrencesAsync(DateTime from, DateTime to, int? categoryId);

        Task<List<EventOccurrenceDto>> GetUpcomingAsync(int count, int days);

        /// <summary>Members' birthdays on the forum dates [from, to). Empty when birthdays are turned off.</summary>
        Task<List<MemberBirthdayDto>> GetBirthdaysAsync(DateTime from, DateTime to);

        Task<EventDetailsDto?> GetEventAsync(int id, DateTime? date);

        Task<List<CalendarEventDto>> GetMyEventsAsync();
        Task<CalendarEventDto> CreateEventAsync(EventFormModel form);
        Task<CalendarEventDto> UpdateEventAsync(int id, EventFormModel form);
        Task DeleteEventAsync(int id);

        /// <summary>Sets the member's answer for one occurrence, or takes it back when <paramref name="status"/> is null.</summary>
        Task<RsvpResultDto> SetRsvpAsync(int id, DateTime date, RsvpStatus? status, int? reminderMinutes);

        Task<List<EventOccurrenceDto>> GetMyRsvpsAsync();
        Task<ReminderSummaryDto> GetRemindersAsync();

        Task AddCategoryAsync(string name, string colour, int sortOrder);
        Task UpdateCategoryAsync(int id, string name, string colour, int sortOrder);
        Task DeleteCategoryAsync(int id);
        Task SaveSettingsAsync(CalendarSettingsDto settings);

        /// <summary>The site's date and time formats, cached briefly. Defaults if they can't be loaded.</summary>
        Task<SiteFormats> GetSiteFormatsAsync();

        /// <summary>Core's active smilies (code to image markup), cached briefly. Empty if they can't be loaded.</summary>
        Task<Dictionary<string, string>> GetSmiliesAsync();
    }
}
