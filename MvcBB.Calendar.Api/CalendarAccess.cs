namespace MvcBB.Calendar.Api
{
    /// <summary>
    /// Who may do what. Pure rules, no data access, so every endpoint applies
    /// them the same way (and they can be tested on their own).
    ///
    /// - Public events are seen by every signed-in member, and by guests when
    ///   an Administrator has allowed it. A private event is seen only by its
    ///   author (it's a personal reminder), not even by staff.
    /// - Any member can add a private event. Public events can be added by
    ///   every member, or only by Moderators and Administrators ("staff"),
    ///   as an Administrator chooses.
    /// - An event's author can edit and delete it; staff can edit and delete
    ///   any public event.
    /// - Members can RSVP to a public event that takes RSVPs, until the
    ///   occurrence is over. "Going" is refused once it's full; "Maybe" isn't.
    /// - Only Administrators manage categories and the calendar's settings.
    /// </summary>
    public static class CalendarAccess
    {
        public static bool IsAuthor(CalendarEvent e, int? viewerId) => viewerId.HasValue && e.AuthorUserId == viewerId.Value;

        public static bool CanViewCalendar(int? viewerId, CalendarSettings settings) => viewerId.HasValue || settings.GuestsCanView;

        public static bool CanView(CalendarEvent e, int? viewerId) =>
            e.Visibility == EventVisibility.Public || IsAuthor(e, viewerId);

        public static bool CanCreate(EventVisibility visibility, int? viewerId, bool isStaff, CalendarSettings settings) =>
            viewerId.HasValue && (visibility == EventVisibility.Private || isStaff || settings.WhoCanPost == PostingPolicy.Members);

        public static bool CanEdit(CalendarEvent e, int? viewerId, bool isStaff) =>
            IsAuthor(e, viewerId) || (viewerId.HasValue && isStaff && e.Visibility == EventVisibility.Public);

        public static bool CanDelete(CalendarEvent e, int? viewerId, bool isStaff) => CanEdit(e, viewerId, isStaff);

        /// <summary>Whether the event takes RSVPs at all (public, with RSVPs turned on).</summary>
        public static bool TakesRsvps(CalendarEvent e) => e.Visibility == EventVisibility.Public && e.AllowRsvp;

        public static bool CanRsvp(EventOccurrence o, int? viewerId, bool hasEnded) =>
            viewerId.HasValue && TakesRsvps(o.Event) && !hasEnded;

        public static bool IsFull(EventOccurrence o) => o.Event.Capacity is int capacity && o.GoingCount >= capacity;

        public static bool CanManage(bool isAdmin) => isAdmin;

        public static EventPermissions For(EventOccurrence o, int? viewerId, bool isStaff, bool hasEnded) => new()
        {
            IsAuthor = IsAuthor(o.Event, viewerId),
            CanEdit = CanEdit(o.Event, viewerId, isStaff),
            CanDelete = CanDelete(o.Event, viewerId, isStaff),
            CanRsvp = CanRsvp(o, viewerId, hasEnded),
            IsFull = IsFull(o),
            HasEnded = hasEnded
        };
    }
}
