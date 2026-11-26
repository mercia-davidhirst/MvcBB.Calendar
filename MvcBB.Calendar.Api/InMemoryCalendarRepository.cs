using MvcBB.API.InMemory;
using MvcBB.Shared.Models.User;

namespace MvcBB.Calendar.Api
{
    /// <summary>
    /// This mod's own in-process store for DataProvider=InMemory, mirroring
    /// core's InMemoryStore pattern but scoped to this mod's data. Registered
    /// as a singleton, so every access goes through <see cref="Lock"/>.
    /// </summary>
    public class CalendarInMemoryStore
    {
        public object Lock { get; } = new();
        public List<CalendarEvent> Events { get; } = new();
        public List<EventRsvp> Rsvps { get; } = new();
        public List<CalendarCategory> Categories { get; } = new();
        public CalendarSettings Settings { get; set; } = new();
        public int NextId;
    }

    public class InMemoryCalendarRepository : ICalendarRepository
    {
        private readonly CalendarInMemoryStore _store;
        private readonly InMemoryStore _coreStore;
        private readonly Func<DateTime> _clock;

        public InMemoryCalendarRepository(CalendarInMemoryStore store, InMemoryStore coreStore)
            : this(store, coreStore, () => DateTime.UtcNow)
        {
        }

        internal InMemoryCalendarRepository(CalendarInMemoryStore store, InMemoryStore coreStore, Func<DateTime> clock)
        {
            _store = store;
            _coreStore = coreStore;
            _clock = clock;
        }

        private string UsernameOf(int userId) =>
            _coreStore.Users.FirstOrDefault(u => u.Id == userId)?.Username ?? string.Empty;

        private int NewId() => ++_store.NextId;

        // ---- Events ----

        public CalendarEvent? GetEvent(int id)
        {
            lock (_store.Lock)
            {
                var stored = _store.Events.FirstOrDefault(e => e.Id == id);
                return stored == null ? null : CopyEvent(stored);
            }
        }

        public IReadOnlyList<CalendarEvent> GetEvents(IReadOnlyCollection<int> ids)
        {
            var set = ids.ToHashSet();
            lock (_store.Lock)
            {
                return _store.Events.Where(e => set.Contains(e.Id)).Select(CopyEvent).ToList();
            }
        }

        public IReadOnlyList<CalendarEvent> GetCandidates(DateTime fromUtc, DateTime toUtc, DateTime untilOnOrAfter, int? viewerId, int? categoryId)
        {
            lock (_store.Lock)
            {
                return _store.Events
                    .Where(e => e.Visibility == EventVisibility.Public || (viewerId.HasValue && e.AuthorUserId == viewerId.Value))
                    .Where(e => categoryId == null || e.CategoryId == categoryId)
                    .Where(e => e.StartsAt < toUtc)
                    .Where(e => e.Recurrence != RecurrenceFrequency.None
                        ? e.RecurrenceUntil == null || e.RecurrenceUntil.Value.Date >= untilOnOrAfter.Date
                        : (e.EndsAt ?? e.StartsAt.AddDays(1)) >= fromUtc)
                    .OrderBy(e => e.StartsAt).ThenBy(e => e.Id)
                    .Select(CopyEvent).ToList();
            }
        }

        public IReadOnlyList<CalendarEvent> GetByAuthor(int authorUserId, int max)
        {
            lock (_store.Lock)
            {
                return _store.Events.Where(e => e.AuthorUserId == authorUserId)
                    .OrderByDescending(e => e.CreatedAt).ThenByDescending(e => e.Id)
                    .Take(max)
                    .Select(CopyEvent).ToList();
            }
        }

        public CalendarEvent AddEvent(CalendarEvent calendarEvent)
        {
            lock (_store.Lock)
            {
                var now = _clock();
                var stored = CopyFields(calendarEvent, new CalendarEvent());
                stored.Id = NewId();
                stored.AuthorUserId = calendarEvent.AuthorUserId;
                stored.CreatedAt = now;
                stored.UpdatedAt = now;
                _store.Events.Add(stored);
                return CopyEvent(stored);
            }
        }

        public void UpdateEvent(CalendarEvent calendarEvent, DateTime? moveRsvpsTo)
        {
            lock (_store.Lock)
            {
                var stored = _store.Events.FirstOrDefault(e => e.Id == calendarEvent.Id);
                if (stored == null) return;
                CopyFields(calendarEvent, stored);
                stored.UpdatedAt = _clock();

                if (moveRsvpsTo is DateTime date)
                {
                    foreach (var rsvp in _store.Rsvps.Where(r => r.EventId == stored.Id))
                        rsvp.OccurrenceDate = date.Date;
                }
            }
        }

        public void DeleteEvent(int id)
        {
            lock (_store.Lock)
            {
                _store.Events.RemoveAll(e => e.Id == id);
                _store.Rsvps.RemoveAll(r => r.EventId == id);
            }
        }

        // ---- RSVPs ----

        public IReadOnlyList<RsvpCount> GetRsvpCounts(IReadOnlyCollection<int> eventIds, DateTime fromDate, DateTime toDate)
        {
            var ids = eventIds.ToHashSet();
            lock (_store.Lock)
            {
                return _store.Rsvps
                    .Where(r => ids.Contains(r.EventId) && r.OccurrenceDate >= fromDate.Date && r.OccurrenceDate <= toDate.Date)
                    .GroupBy(r => (r.EventId, r.OccurrenceDate, r.Status))
                    .Select(g => new RsvpCount { EventId = g.Key.EventId, OccurrenceDate = g.Key.OccurrenceDate, Status = g.Key.Status, Count = g.Count() })
                    .ToList();
            }
        }

        public IReadOnlyList<EventRsvp> GetUserRsvps(int userId, IReadOnlyCollection<int> eventIds, DateTime fromDate, DateTime toDate)
        {
            var ids = eventIds.ToHashSet();
            lock (_store.Lock)
            {
                return _store.Rsvps
                    .Where(r => r.UserId == userId && ids.Contains(r.EventId) && r.OccurrenceDate >= fromDate.Date && r.OccurrenceDate <= toDate.Date)
                    .Select(CopyRsvp).ToList();
            }
        }

        public IReadOnlyList<EventRsvp> GetUserRsvpsFrom(int userId, DateTime fromDate)
        {
            lock (_store.Lock)
            {
                return _store.Rsvps
                    .Where(r => r.UserId == userId && r.OccurrenceDate >= fromDate.Date)
                    .OrderBy(r => r.OccurrenceDate)
                    .Select(CopyRsvp).ToList();
            }
        }

        public IReadOnlyList<EventRsvp> GetAttendees(int eventId, DateTime date)
        {
            lock (_store.Lock)
            {
                return _store.Rsvps
                    .Where(r => r.EventId == eventId && r.OccurrenceDate == date.Date)
                    .OrderBy(r => r.Status).ThenBy(r => r.CreatedAt).ThenBy(r => r.UserId)
                    .Select(CopyRsvp).ToList();
            }
        }

        public RsvpResult SetRsvp(EventRsvp rsvp, int? capacity)
        {
            lock (_store.Lock)
            {
                var date = rsvp.OccurrenceDate.Date;
                var existing = _store.Rsvps.FirstOrDefault(r => r.EventId == rsvp.EventId && r.OccurrenceDate == date && r.UserId == rsvp.UserId);

                if (rsvp.Status == RsvpStatus.Going && capacity is int max && existing?.Status != RsvpStatus.Going)
                {
                    var going = _store.Rsvps.Count(r => r.EventId == rsvp.EventId && r.OccurrenceDate == date
                        && r.Status == RsvpStatus.Going && r.UserId != rsvp.UserId);
                    if (going >= max) return RsvpResult.Full;
                }

                if (existing == null)
                {
                    _store.Rsvps.Add(new EventRsvp
                    {
                        EventId = rsvp.EventId,
                        OccurrenceDate = date,
                        UserId = rsvp.UserId,
                        Status = rsvp.Status,
                        ReminderMinutes = rsvp.ReminderMinutes,
                        CreatedAt = _clock()
                    });
                }
                else
                {
                    if (existing.Status != rsvp.Status) existing.CreatedAt = _clock();
                    existing.Status = rsvp.Status;
                    existing.ReminderMinutes = rsvp.ReminderMinutes;
                }
                return RsvpResult.Saved;
            }
        }

        public void RemoveRsvp(int eventId, DateTime date, int userId)
        {
            lock (_store.Lock)
            {
                _store.Rsvps.RemoveAll(r => r.EventId == eventId && r.OccurrenceDate == date.Date && r.UserId == userId);
            }
        }

        // ---- Categories ----

        public IReadOnlyList<CalendarCategory> GetCategories()
        {
            lock (_store.Lock)
            {
                return _store.Categories.OrderBy(c => c.SortOrder).ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase).ThenBy(c => c.Id)
                    .Select(CopyCategory).ToList();
            }
        }

        public CalendarCategory? GetCategory(int id)
        {
            lock (_store.Lock)
            {
                var stored = _store.Categories.FirstOrDefault(c => c.Id == id);
                return stored == null ? null : CopyCategory(stored);
            }
        }

        public CalendarCategory AddCategory(CalendarCategory category)
        {
            lock (_store.Lock)
            {
                var stored = new CalendarCategory { Id = NewId(), Name = category.Name, Colour = category.Colour, SortOrder = category.SortOrder };
                _store.Categories.Add(stored);
                return CopyCategory(stored);
            }
        }

        public void UpdateCategory(CalendarCategory category)
        {
            lock (_store.Lock)
            {
                var stored = _store.Categories.FirstOrDefault(c => c.Id == category.Id);
                if (stored == null) return;
                stored.Name = category.Name;
                stored.Colour = category.Colour;
                stored.SortOrder = category.SortOrder;
            }
        }

        public void DeleteCategory(int id)
        {
            lock (_store.Lock)
            {
                _store.Categories.RemoveAll(c => c.Id == id);
                foreach (var e in _store.Events.Where(e => e.CategoryId == id))
                    e.CategoryId = null;
            }
        }

        // ---- Birthdays ----

        public IReadOnlyList<MemberBirthdayRow> GetBirthdays(IReadOnlyCollection<int> months)
        {
            var set = months.ToHashSet();
            return _coreStore.Users
                .Where(u => u.Role != UserRole.Deleted && u.BirthDay.HasValue && u.BirthMonth.HasValue && set.Contains(u.BirthMonth.Value))
                .Select(u => new MemberBirthdayRow { UserId = u.Id, Username = u.Username, Day = u.BirthDay!.Value, Month = u.BirthMonth!.Value, Year = u.BirthYear })
                .ToList();
        }

        // ---- Settings ----

        public CalendarSettings GetSettings()
        {
            lock (_store.Lock)
            {
                return new CalendarSettings { GuestsCanView = _store.Settings.GuestsCanView, WhoCanPost = _store.Settings.WhoCanPost, FirstDayOfWeek = _store.Settings.FirstDayOfWeek, ShowBirthdays = _store.Settings.ShowBirthdays };
            }
        }

        public void SaveSettings(CalendarSettings settings)
        {
            lock (_store.Lock)
            {
                _store.Settings = new CalendarSettings { GuestsCanView = settings.GuestsCanView, WhoCanPost = settings.WhoCanPost, FirstDayOfWeek = settings.FirstDayOfWeek, ShowBirthdays = settings.ShowBirthdays };
            }
        }

        // ---- Helpers (call with the lock held) ----

        /// <summary>The fields an edit can change.</summary>
        private static CalendarEvent CopyFields(CalendarEvent from, CalendarEvent to)
        {
            to.Title = from.Title;
            to.Description = from.Description;
            to.Location = from.Location;
            to.StartsAt = DateTime.SpecifyKind(from.StartsAt, DateTimeKind.Utc);
            to.EndsAt = from.EndsAt.HasValue ? DateTime.SpecifyKind(from.EndsAt.Value, DateTimeKind.Utc) : null;
            to.IsAllDay = from.IsAllDay;
            to.CategoryId = from.CategoryId;
            to.Visibility = from.Visibility;
            to.AllowRsvp = from.AllowRsvp;
            to.Capacity = from.Capacity;
            to.Recurrence = from.Recurrence;
            to.RecurrenceInterval = from.RecurrenceInterval;
            to.RecurrenceUntil = from.RecurrenceUntil?.Date;
            return to;
        }

        private CalendarEvent CopyEvent(CalendarEvent e)
        {
            var copy = CopyFields(e, new CalendarEvent());
            copy.Id = e.Id;
            copy.AuthorUserId = e.AuthorUserId;
            copy.AuthorUsername = UsernameOf(e.AuthorUserId);
            copy.CreatedAt = e.CreatedAt;
            copy.UpdatedAt = e.UpdatedAt;
            var category = e.CategoryId.HasValue ? _store.Categories.FirstOrDefault(c => c.Id == e.CategoryId.Value) : null;
            copy.CategoryName = category?.Name ?? string.Empty;
            copy.CategoryColour = category?.Colour ?? string.Empty;
            return copy;
        }

        private EventRsvp CopyRsvp(EventRsvp r) => new()
        {
            EventId = r.EventId,
            OccurrenceDate = r.OccurrenceDate,
            UserId = r.UserId,
            Username = UsernameOf(r.UserId),
            Status = r.Status,
            ReminderMinutes = r.ReminderMinutes,
            CreatedAt = r.CreatedAt
        };

        private CalendarCategory CopyCategory(CalendarCategory c) => new()
        {
            Id = c.Id,
            Name = c.Name,
            Colour = c.Colour,
            SortOrder = c.SortOrder,
            EventCount = _store.Events.Count(e => e.CategoryId == c.Id)
        };
    }
}
