using Dapper;
using MvcBB.API.PostgreSql;

namespace MvcBB.Calendar.Api
{
    // Column names map to properties via Dapper.DefaultTypeMap.MatchNamesWithUnderscores,
    // which core's PostgreSQL provider turns on.
    public class PostgreSqlCalendarRepository : ICalendarRepository
    {
        private const string EventSelect = @"
            SELECT e.id, e.author_user_id, u.username AS author_username, e.title, e.description, e.location,
                   e.starts_at, e.ends_at, e.is_all_day, e.category_id,
                   COALESCE(c.name, '') AS category_name, COALESCE(c.colour, '') AS category_colour,
                   e.visibility::int AS visibility, e.allow_rsvp, e.capacity,
                   e.recurrence::int AS recurrence, e.recurrence_interval,
                   e.recurrence_until::timestamp AS recurrence_until, e.created_at, e.updated_at
            FROM public.mod_calendar_events e
            INNER JOIN public.users u ON u.id = e.author_user_id
            LEFT JOIN public.mod_calendar_categories c ON c.id = e.category_id";

        private const string RsvpSelect = @"
            SELECT r.event_id, r.occurrence_date::timestamp AS occurrence_date, r.user_id, u.username,
                   r.status::int AS status, r.reminder_minutes, r.created_at
            FROM public.mod_calendar_rsvps r
            INNER JOIN public.users u ON u.id = r.user_id";

        private const string CategorySelect = @"
            SELECT c.id, c.name, c.colour, c.sort_order,
                   (SELECT COUNT(*)::int FROM public.mod_calendar_events e WHERE e.category_id = c.id) AS event_count
            FROM public.mod_calendar_categories c";

        private const string Now = "(NOW() AT TIME ZONE 'utc')";

        private readonly IPostgreSqlConnectionFactory _connectionFactory;

        public PostgreSqlCalendarRepository(IPostgreSqlConnectionFactory connectionFactory)
        {
            _connectionFactory = connectionFactory;
        }

        // ---- Events ----

        public CalendarEvent? GetEvent(int id)
        {
            using var connection = _connectionFactory.CreateConnection();
            return connection.QuerySingleOrDefault<CalendarEvent>(EventSelect + " WHERE e.id = @Id", new { Id = id });
        }

        public IReadOnlyList<CalendarEvent> GetEvents(IReadOnlyCollection<int> ids)
        {
            if (ids.Count == 0) return Array.Empty<CalendarEvent>();
            using var connection = _connectionFactory.CreateConnection();
            return connection.Query<CalendarEvent>(EventSelect + " WHERE e.id = ANY(@Ids)", new { Ids = ids.Distinct().ToArray() }).ToList();
        }

        public IReadOnlyList<CalendarEvent> GetCandidates(DateTime fromUtc, DateTime toUtc, DateTime untilOnOrAfter, int? viewerId, int? categoryId)
        {
            using var connection = _connectionFactory.CreateConnection();
            return connection.Query<CalendarEvent>(EventSelect + @"
                WHERE (e.visibility = 0 OR e.author_user_id = @ViewerId::int)
                  AND (@CategoryId::int IS NULL OR e.category_id = @CategoryId::int)
                  AND e.starts_at < @ToUtc
                  AND ((e.recurrence <> 0 AND (e.recurrence_until IS NULL OR e.recurrence_until >= @UntilOnOrAfter::date))
                       OR (e.recurrence = 0 AND COALESCE(e.ends_at, e.starts_at + INTERVAL '1 day') >= @FromUtc))
                ORDER BY e.starts_at, e.id",
                new { ViewerId = viewerId, CategoryId = categoryId, FromUtc = Unspecified(fromUtc), ToUtc = Unspecified(toUtc), UntilOnOrAfter = untilOnOrAfter.Date }).ToList();
        }

        public IReadOnlyList<CalendarEvent> GetByAuthor(int authorUserId, int max)
        {
            using var connection = _connectionFactory.CreateConnection();
            return connection.Query<CalendarEvent>(EventSelect + @"
                WHERE e.author_user_id = @AuthorUserId
                ORDER BY e.created_at DESC, e.id DESC
                LIMIT @Take", new { AuthorUserId = authorUserId, Take = max }).ToList();
        }

        public CalendarEvent AddEvent(CalendarEvent e)
        {
            using var connection = _connectionFactory.CreateConnection();
            var id = connection.QuerySingle<int>($@"
                INSERT INTO public.mod_calendar_events
                    (author_user_id, title, description, location, starts_at, ends_at, is_all_day, category_id, visibility,
                     allow_rsvp, capacity, recurrence, recurrence_interval, recurrence_until, created_at, updated_at)
                VALUES
                    (@AuthorUserId, @Title, @Description, @Location, @StartsAt, @EndsAt, @IsAllDay, @CategoryId, @Visibility,
                     @AllowRsvp, @Capacity, @Recurrence, @RecurrenceInterval, @RecurrenceUntil::date, {Now}, {Now})
                RETURNING id", Parameters(e));
            return GetEvent(id)!;
        }

        public void UpdateEvent(CalendarEvent e, DateTime? moveRsvpsTo)
        {
            using var connection = _connectionFactory.CreateConnection();
            connection.Open();
            using var transaction = connection.BeginTransaction();

            connection.Execute($@"
                UPDATE public.mod_calendar_events
                SET title = @Title, description = @Description, location = @Location, starts_at = @StartsAt, ends_at = @EndsAt,
                    is_all_day = @IsAllDay, category_id = @CategoryId, visibility = @Visibility, allow_rsvp = @AllowRsvp,
                    capacity = @Capacity, recurrence = @Recurrence, recurrence_interval = @RecurrenceInterval,
                    recurrence_until = @RecurrenceUntil::date, updated_at = {Now}
                WHERE id = @Id", Parameters(e), transaction);

            if (moveRsvpsTo is DateTime date)
            {
                connection.Execute("UPDATE public.mod_calendar_rsvps SET occurrence_date = @Date::date WHERE event_id = @Id",
                    new { e.Id, Date = date.Date }, transaction);
            }

            transaction.Commit();
        }

        public void DeleteEvent(int id)
        {
            using var connection = _connectionFactory.CreateConnection();
            connection.Execute("DELETE FROM public.mod_calendar_events WHERE id = @Id", new { Id = id });
        }

        // ---- RSVPs ----

        public IReadOnlyList<RsvpCount> GetRsvpCounts(IReadOnlyCollection<int> eventIds, DateTime fromDate, DateTime toDate)
        {
            if (eventIds.Count == 0) return Array.Empty<RsvpCount>();
            using var connection = _connectionFactory.CreateConnection();
            return connection.Query<RsvpCount>(@"
                SELECT event_id, occurrence_date::timestamp AS occurrence_date, status::int AS status, COUNT(*)::int AS count
                FROM public.mod_calendar_rsvps
                WHERE event_id = ANY(@Ids) AND occurrence_date BETWEEN @FromDate::date AND @ToDate::date
                GROUP BY event_id, occurrence_date, status",
                new { Ids = eventIds.Distinct().ToArray(), FromDate = fromDate.Date, ToDate = toDate.Date }).ToList();
        }

        public IReadOnlyList<EventRsvp> GetUserRsvps(int userId, IReadOnlyCollection<int> eventIds, DateTime fromDate, DateTime toDate)
        {
            if (eventIds.Count == 0) return Array.Empty<EventRsvp>();
            using var connection = _connectionFactory.CreateConnection();
            return connection.Query<EventRsvp>(RsvpSelect + @"
                WHERE r.user_id = @UserId AND r.event_id = ANY(@Ids) AND r.occurrence_date BETWEEN @FromDate::date AND @ToDate::date",
                new { UserId = userId, Ids = eventIds.Distinct().ToArray(), FromDate = fromDate.Date, ToDate = toDate.Date }).ToList();
        }

        public IReadOnlyList<EventRsvp> GetUserRsvpsFrom(int userId, DateTime fromDate)
        {
            using var connection = _connectionFactory.CreateConnection();
            return connection.Query<EventRsvp>(RsvpSelect + @"
                WHERE r.user_id = @UserId AND r.occurrence_date >= @FromDate::date
                ORDER BY r.occurrence_date", new { UserId = userId, FromDate = fromDate.Date }).ToList();
        }

        public IReadOnlyList<EventRsvp> GetAttendees(int eventId, DateTime date)
        {
            using var connection = _connectionFactory.CreateConnection();
            return connection.Query<EventRsvp>(RsvpSelect + @"
                WHERE r.event_id = @EventId AND r.occurrence_date = @Date::date
                ORDER BY r.status, r.created_at, r.user_id", new { EventId = eventId, Date = date.Date }).ToList();
        }

        public RsvpResult SetRsvp(EventRsvp rsvp, int? capacity)
        {
            using var connection = _connectionFactory.CreateConnection();
            connection.Open();
            using var transaction = connection.BeginTransaction();

            // Lock the event's row so two members can't both take the last place.
            connection.Execute("SELECT id FROM public.mod_calendar_events WHERE id = @Id FOR UPDATE", new { Id = rsvp.EventId }, transaction);

            var parameters = new
            {
                rsvp.EventId,
                Date = rsvp.OccurrenceDate.Date,
                rsvp.UserId,
                Status = (int)rsvp.Status,
                rsvp.ReminderMinutes
            };

            var current = connection.QuerySingleOrDefault<int?>(@"
                SELECT status::int FROM public.mod_calendar_rsvps
                WHERE event_id = @EventId AND occurrence_date = @Date::date AND user_id = @UserId", parameters, transaction);

            if (rsvp.Status == RsvpStatus.Going && capacity is int max && current != (int)RsvpStatus.Going)
            {
                var going = connection.ExecuteScalar<int>(@"
                    SELECT COUNT(*)::int FROM public.mod_calendar_rsvps
                    WHERE event_id = @EventId AND occurrence_date = @Date::date AND status = 1 AND user_id <> @UserId", parameters, transaction);
                if (going >= max) return RsvpResult.Full;
            }

            if (current == null)
            {
                connection.Execute($@"
                    INSERT INTO public.mod_calendar_rsvps (event_id, occurrence_date, user_id, status, reminder_minutes, created_at)
                    VALUES (@EventId, @Date::date, @UserId, @Status, @ReminderMinutes, {Now})", parameters, transaction);
            }
            else
            {
                connection.Execute($@"
                    UPDATE public.mod_calendar_rsvps
                    SET status = @Status, reminder_minutes = @ReminderMinutes,
                        created_at = CASE WHEN status = @Status THEN created_at ELSE {Now} END
                    WHERE event_id = @EventId AND occurrence_date = @Date::date AND user_id = @UserId", parameters, transaction);
            }

            transaction.Commit();
            return RsvpResult.Saved;
        }

        public void RemoveRsvp(int eventId, DateTime date, int userId)
        {
            using var connection = _connectionFactory.CreateConnection();
            connection.Execute("DELETE FROM public.mod_calendar_rsvps WHERE event_id = @EventId AND occurrence_date = @Date::date AND user_id = @UserId",
                new { EventId = eventId, Date = date.Date, UserId = userId });
        }

        // ---- Categories ----

        public IReadOnlyList<CalendarCategory> GetCategories()
        {
            using var connection = _connectionFactory.CreateConnection();
            return connection.Query<CalendarCategory>(CategorySelect + " ORDER BY c.sort_order, c.name, c.id").ToList();
        }

        public CalendarCategory? GetCategory(int id)
        {
            using var connection = _connectionFactory.CreateConnection();
            return connection.QuerySingleOrDefault<CalendarCategory>(CategorySelect + " WHERE c.id = @Id", new { Id = id });
        }

        public CalendarCategory AddCategory(CalendarCategory category)
        {
            using var connection = _connectionFactory.CreateConnection();
            var id = connection.QuerySingle<int>(@"
                INSERT INTO public.mod_calendar_categories (name, colour, sort_order)
                VALUES (@Name, @Colour, @SortOrder)
                RETURNING id", new { category.Name, category.Colour, category.SortOrder });
            return GetCategory(id)!;
        }

        public void UpdateCategory(CalendarCategory category)
        {
            using var connection = _connectionFactory.CreateConnection();
            connection.Execute("UPDATE public.mod_calendar_categories SET name = @Name, colour = @Colour, sort_order = @SortOrder WHERE id = @Id",
                new { category.Id, category.Name, category.Colour, category.SortOrder });
        }

        public void DeleteCategory(int id)
        {
            using var connection = _connectionFactory.CreateConnection();
            connection.Execute("DELETE FROM public.mod_calendar_categories WHERE id = @Id", new { Id = id });
        }

        // ---- Birthdays ----

        public IReadOnlyList<MemberBirthdayRow> GetBirthdays(IReadOnlyCollection<int> months)
        {
            if (months.Count == 0) return Array.Empty<MemberBirthdayRow>();
            using var connection = _connectionFactory.CreateConnection();
            return connection.Query<MemberBirthdayRow>(@"
                SELECT id AS user_id, username::text AS username, birth_day::int AS day, birth_month::int AS month, birth_year::int AS year
                FROM public.users
                WHERE role <> 3 AND birth_day IS NOT NULL AND birth_month = ANY(@Months)", new { Months = months.Distinct().ToArray() }).ToList();
        }

        // ---- Settings ----

        public CalendarSettings GetSettings()
        {
            using var connection = _connectionFactory.CreateConnection();
            var rows = connection.Query<SettingRow>("SELECT name, value FROM public.mod_calendar_settings");
            return CalendarMod.SettingsFrom(rows.Select(r => (r.Name, r.Value)));
        }

        public void SaveSettings(CalendarSettings settings)
        {
            using var connection = _connectionFactory.CreateConnection();
            connection.Open();
            using var transaction = connection.BeginTransaction();
            foreach (var (name, value) in CalendarMod.RowsFrom(settings))
            {
                connection.Execute(@"
                    INSERT INTO public.mod_calendar_settings (name, value) VALUES (@Name, @Value)
                    ON CONFLICT (name) DO UPDATE SET value = EXCLUDED.value", new { Name = name, Value = value }, transaction);
            }
            transaction.Commit();
        }

        // Npgsql refuses a UTC-kind DateTime for a "timestamp without time zone" column.
        private static DateTime Unspecified(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Unspecified);

        private static DateTime? Unspecified(DateTime? value) => value.HasValue ? Unspecified(value.Value) : null;

        private static object Parameters(CalendarEvent e) => new
        {
            e.Id,
            e.AuthorUserId,
            e.Title,
            e.Description,
            e.Location,
            StartsAt = Unspecified(e.StartsAt),
            EndsAt = Unspecified(e.EndsAt),
            e.IsAllDay,
            e.CategoryId,
            Visibility = (int)e.Visibility,
            e.AllowRsvp,
            e.Capacity,
            Recurrence = (int)e.Recurrence,
            e.RecurrenceInterval,
            RecurrenceUntil = Unspecified(e.RecurrenceUntil?.Date)
        };
    }
}
