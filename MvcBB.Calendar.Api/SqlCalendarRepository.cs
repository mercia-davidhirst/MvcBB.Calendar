using Dapper;
using MvcBB.API.SQL;

namespace MvcBB.Calendar.Api
{
    public class SqlCalendarRepository : ICalendarRepository
    {
        private const string EventSelect = @"
            SELECT e.Id, e.AuthorUserId, u.Username AS AuthorUsername, e.Title, e.Description, e.Location,
                   e.StartsAt, e.EndsAt, e.IsAllDay, e.CategoryId,
                   ISNULL(c.Name, N'') AS CategoryName, ISNULL(c.Colour, '') AS CategoryColour,
                   CAST(e.Visibility AS INT) AS Visibility, e.AllowRsvp, e.Capacity,
                   CAST(e.Recurrence AS INT) AS Recurrence, e.RecurrenceInterval,
                   CAST(e.RecurrenceUntil AS DATETIME2(0)) AS RecurrenceUntil, e.CreatedAt, e.UpdatedAt
            FROM dbo.Mod_Calendar_Events e
            INNER JOIN dbo.Users u ON u.Id = e.AuthorUserId
            LEFT JOIN dbo.Mod_Calendar_Categories c ON c.Id = e.CategoryId";

        private const string RsvpSelect = @"
            SELECT r.EventId, CAST(r.OccurrenceDate AS DATETIME2(0)) AS OccurrenceDate, r.UserId, u.Username,
                   CAST(r.Status AS INT) AS Status, r.ReminderMinutes, r.CreatedAt
            FROM dbo.Mod_Calendar_Rsvps r
            INNER JOIN dbo.Users u ON u.Id = r.UserId";

        private const string CategorySelect = @"
            SELECT c.Id, c.Name, c.Colour, c.SortOrder,
                   (SELECT COUNT(*) FROM dbo.Mod_Calendar_Events e WHERE e.CategoryId = c.Id) AS EventCount
            FROM dbo.Mod_Calendar_Categories c";

        private readonly ISqlConnectionFactory _connectionFactory;

        public SqlCalendarRepository(ISqlConnectionFactory connectionFactory)
        {
            _connectionFactory = connectionFactory;
        }

        // ---- Events ----

        public CalendarEvent? GetEvent(int id)
        {
            using var connection = _connectionFactory.CreateConnection();
            return connection.QuerySingleOrDefault<CalendarEvent>(EventSelect + " WHERE e.Id = @Id", new { Id = id });
        }

        public IReadOnlyList<CalendarEvent> GetEvents(IReadOnlyCollection<int> ids)
        {
            if (ids.Count == 0) return Array.Empty<CalendarEvent>();
            using var connection = _connectionFactory.CreateConnection();
            return connection.Query<CalendarEvent>(EventSelect + " WHERE e.Id IN @Ids", new { Ids = ids.Distinct().ToList() }).ToList();
        }

        public IReadOnlyList<CalendarEvent> GetCandidates(DateTime fromUtc, DateTime toUtc, DateTime untilOnOrAfter, int? viewerId, int? categoryId)
        {
            using var connection = _connectionFactory.CreateConnection();
            return connection.Query<CalendarEvent>(EventSelect + @"
                WHERE (e.Visibility = 0 OR e.AuthorUserId = @ViewerId)
                  AND (@CategoryId IS NULL OR e.CategoryId = @CategoryId)
                  AND e.StartsAt < @ToUtc
                  AND ((e.Recurrence <> 0 AND (e.RecurrenceUntil IS NULL OR e.RecurrenceUntil >= @UntilOnOrAfter))
                       OR (e.Recurrence = 0 AND ISNULL(e.EndsAt, DATEADD(DAY, 1, e.StartsAt)) >= @FromUtc))
                ORDER BY e.StartsAt, e.Id",
                new { ViewerId = viewerId, CategoryId = categoryId, FromUtc = fromUtc, ToUtc = toUtc, UntilOnOrAfter = untilOnOrAfter.Date }).ToList();
        }

        public IReadOnlyList<CalendarEvent> GetByAuthor(int authorUserId, int max)
        {
            using var connection = _connectionFactory.CreateConnection();
            return connection.Query<CalendarEvent>(EventSelect + @"
                WHERE e.AuthorUserId = @AuthorUserId
                ORDER BY e.CreatedAt DESC, e.Id DESC
                OFFSET 0 ROWS FETCH NEXT @Take ROWS ONLY", new { AuthorUserId = authorUserId, Take = max }).ToList();
        }

        public CalendarEvent AddEvent(CalendarEvent e)
        {
            using var connection = _connectionFactory.CreateConnection();
            var id = connection.QuerySingle<int>(@"
                INSERT INTO dbo.Mod_Calendar_Events
                    (AuthorUserId, Title, Description, Location, StartsAt, EndsAt, IsAllDay, CategoryId, Visibility,
                     AllowRsvp, Capacity, Recurrence, RecurrenceInterval, RecurrenceUntil, CreatedAt, UpdatedAt)
                OUTPUT inserted.Id
                VALUES
                    (@AuthorUserId, @Title, @Description, @Location, @StartsAt, @EndsAt, @IsAllDay, @CategoryId, @Visibility,
                     @AllowRsvp, @Capacity, @Recurrence, @RecurrenceInterval, @RecurrenceUntil, SYSUTCDATETIME(), SYSUTCDATETIME())",
                Parameters(e));
            return GetEvent(id)!;
        }

        public void UpdateEvent(CalendarEvent e, DateTime? moveRsvpsTo)
        {
            using var connection = _connectionFactory.CreateConnection();
            connection.Open();
            using var transaction = connection.BeginTransaction();

            connection.Execute(@"
                UPDATE dbo.Mod_Calendar_Events
                SET Title = @Title, Description = @Description, Location = @Location, StartsAt = @StartsAt, EndsAt = @EndsAt,
                    IsAllDay = @IsAllDay, CategoryId = @CategoryId, Visibility = @Visibility, AllowRsvp = @AllowRsvp,
                    Capacity = @Capacity, Recurrence = @Recurrence, RecurrenceInterval = @RecurrenceInterval,
                    RecurrenceUntil = @RecurrenceUntil, UpdatedAt = SYSUTCDATETIME()
                WHERE Id = @Id", Parameters(e), transaction);

            if (moveRsvpsTo is DateTime date)
            {
                connection.Execute("UPDATE dbo.Mod_Calendar_Rsvps SET OccurrenceDate = @Date WHERE EventId = @Id",
                    new { e.Id, Date = date.Date }, transaction);
            }

            transaction.Commit();
        }

        public void DeleteEvent(int id)
        {
            using var connection = _connectionFactory.CreateConnection();
            connection.Execute("DELETE FROM dbo.Mod_Calendar_Events WHERE Id = @Id", new { Id = id });
        }

        // ---- RSVPs ----

        public IReadOnlyList<RsvpCount> GetRsvpCounts(IReadOnlyCollection<int> eventIds, DateTime fromDate, DateTime toDate)
        {
            if (eventIds.Count == 0) return Array.Empty<RsvpCount>();
            using var connection = _connectionFactory.CreateConnection();
            return connection.Query<RsvpCount>(@"
                SELECT EventId, CAST(OccurrenceDate AS DATETIME2(0)) AS OccurrenceDate, CAST(Status AS INT) AS Status, COUNT(*) AS Count
                FROM dbo.Mod_Calendar_Rsvps
                WHERE EventId IN @Ids AND OccurrenceDate BETWEEN @FromDate AND @ToDate
                GROUP BY EventId, OccurrenceDate, Status",
                new { Ids = eventIds.Distinct().ToList(), FromDate = fromDate.Date, ToDate = toDate.Date }).ToList();
        }

        public IReadOnlyList<EventRsvp> GetUserRsvps(int userId, IReadOnlyCollection<int> eventIds, DateTime fromDate, DateTime toDate)
        {
            if (eventIds.Count == 0) return Array.Empty<EventRsvp>();
            using var connection = _connectionFactory.CreateConnection();
            return connection.Query<EventRsvp>(RsvpSelect + @"
                WHERE r.UserId = @UserId AND r.EventId IN @Ids AND r.OccurrenceDate BETWEEN @FromDate AND @ToDate",
                new { UserId = userId, Ids = eventIds.Distinct().ToList(), FromDate = fromDate.Date, ToDate = toDate.Date }).ToList();
        }

        public IReadOnlyList<EventRsvp> GetUserRsvpsFrom(int userId, DateTime fromDate)
        {
            using var connection = _connectionFactory.CreateConnection();
            return connection.Query<EventRsvp>(RsvpSelect + @"
                WHERE r.UserId = @UserId AND r.OccurrenceDate >= @FromDate
                ORDER BY r.OccurrenceDate", new { UserId = userId, FromDate = fromDate.Date }).ToList();
        }

        public IReadOnlyList<EventRsvp> GetAttendees(int eventId, DateTime date)
        {
            using var connection = _connectionFactory.CreateConnection();
            return connection.Query<EventRsvp>(RsvpSelect + @"
                WHERE r.EventId = @EventId AND r.OccurrenceDate = @Date
                ORDER BY r.Status, r.CreatedAt, r.UserId", new { EventId = eventId, Date = date.Date }).ToList();
        }

        public RsvpResult SetRsvp(EventRsvp rsvp, int? capacity)
        {
            using var connection = _connectionFactory.CreateConnection();
            connection.Open();
            using var transaction = connection.BeginTransaction();

            // Lock the event's row so two members can't both take the last place.
            connection.Execute("SELECT Id FROM dbo.Mod_Calendar_Events WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id",
                new { Id = rsvp.EventId }, transaction);

            var parameters = new
            {
                rsvp.EventId,
                Date = rsvp.OccurrenceDate.Date,
                rsvp.UserId,
                Status = (int)rsvp.Status,
                rsvp.ReminderMinutes
            };

            var current = connection.QuerySingleOrDefault<int?>(@"
                SELECT CAST(Status AS INT) FROM dbo.Mod_Calendar_Rsvps
                WHERE EventId = @EventId AND OccurrenceDate = @Date AND UserId = @UserId", parameters, transaction);

            if (rsvp.Status == RsvpStatus.Going && capacity is int max && current != (int)RsvpStatus.Going)
            {
                var going = connection.ExecuteScalar<int>(@"
                    SELECT COUNT(*) FROM dbo.Mod_Calendar_Rsvps
                    WHERE EventId = @EventId AND OccurrenceDate = @Date AND Status = 1 AND UserId <> @UserId", parameters, transaction);
                if (going >= max) return RsvpResult.Full;
            }

            if (current == null)
            {
                connection.Execute(@"
                    INSERT INTO dbo.Mod_Calendar_Rsvps (EventId, OccurrenceDate, UserId, Status, ReminderMinutes, CreatedAt)
                    VALUES (@EventId, @Date, @UserId, @Status, @ReminderMinutes, SYSUTCDATETIME())", parameters, transaction);
            }
            else
            {
                connection.Execute(@"
                    UPDATE dbo.Mod_Calendar_Rsvps
                    SET Status = @Status, ReminderMinutes = @ReminderMinutes,
                        CreatedAt = CASE WHEN Status = @Status THEN CreatedAt ELSE SYSUTCDATETIME() END
                    WHERE EventId = @EventId AND OccurrenceDate = @Date AND UserId = @UserId", parameters, transaction);
            }

            transaction.Commit();
            return RsvpResult.Saved;
        }

        public void RemoveRsvp(int eventId, DateTime date, int userId)
        {
            using var connection = _connectionFactory.CreateConnection();
            connection.Execute("DELETE FROM dbo.Mod_Calendar_Rsvps WHERE EventId = @EventId AND OccurrenceDate = @Date AND UserId = @UserId",
                new { EventId = eventId, Date = date.Date, UserId = userId });
        }

        // ---- Categories ----

        public IReadOnlyList<CalendarCategory> GetCategories()
        {
            using var connection = _connectionFactory.CreateConnection();
            return connection.Query<CalendarCategory>(CategorySelect + " ORDER BY c.SortOrder, c.Name, c.Id").ToList();
        }

        public CalendarCategory? GetCategory(int id)
        {
            using var connection = _connectionFactory.CreateConnection();
            return connection.QuerySingleOrDefault<CalendarCategory>(CategorySelect + " WHERE c.Id = @Id", new { Id = id });
        }

        public CalendarCategory AddCategory(CalendarCategory category)
        {
            using var connection = _connectionFactory.CreateConnection();
            var id = connection.QuerySingle<int>(@"
                INSERT INTO dbo.Mod_Calendar_Categories (Name, Colour, SortOrder)
                OUTPUT inserted.Id
                VALUES (@Name, @Colour, @SortOrder)", new { category.Name, category.Colour, category.SortOrder });
            return GetCategory(id)!;
        }

        public void UpdateCategory(CalendarCategory category)
        {
            using var connection = _connectionFactory.CreateConnection();
            connection.Execute("UPDATE dbo.Mod_Calendar_Categories SET Name = @Name, Colour = @Colour, SortOrder = @SortOrder WHERE Id = @Id",
                new { category.Id, category.Name, category.Colour, category.SortOrder });
        }

        public void DeleteCategory(int id)
        {
            using var connection = _connectionFactory.CreateConnection();
            connection.Execute("DELETE FROM dbo.Mod_Calendar_Categories WHERE Id = @Id", new { Id = id });
        }

        // ---- Birthdays ----

        public IReadOnlyList<MemberBirthdayRow> GetBirthdays(IReadOnlyCollection<int> months)
        {
            if (months.Count == 0) return Array.Empty<MemberBirthdayRow>();
            using var connection = _connectionFactory.CreateConnection();
            return connection.Query<MemberBirthdayRow>(@"
                SELECT Id AS UserId, Username, CAST(BirthDay AS INT) AS Day, CAST(BirthMonth AS INT) AS Month, CAST(BirthYear AS INT) AS Year
                FROM dbo.Users
                WHERE Role <> 3 AND BirthDay IS NOT NULL AND BirthMonth IN @Months", new { Months = months.Distinct().ToList() }).ToList();
        }

        // ---- Settings ----

        public CalendarSettings GetSettings()
        {
            using var connection = _connectionFactory.CreateConnection();
            var rows = connection.Query<SettingRow>("SELECT Name, Value FROM dbo.Mod_Calendar_Settings");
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
                    UPDATE dbo.Mod_Calendar_Settings WITH (UPDLOCK, SERIALIZABLE) SET Value = @Value WHERE Name = @Name;
                    IF @@ROWCOUNT = 0 INSERT INTO dbo.Mod_Calendar_Settings (Name, Value) VALUES (@Name, @Value);",
                    new { Name = name, Value = value }, transaction);
            }
            transaction.Commit();
        }

        private static object Parameters(CalendarEvent e) => new
        {
            e.Id,
            e.AuthorUserId,
            e.Title,
            e.Description,
            e.Location,
            e.StartsAt,
            e.EndsAt,
            e.IsAllDay,
            e.CategoryId,
            Visibility = (int)e.Visibility,
            e.AllowRsvp,
            e.Capacity,
            Recurrence = (int)e.Recurrence,
            e.RecurrenceInterval,
            RecurrenceUntil = e.RecurrenceUntil?.Date
        };
    }

    internal sealed class SettingRow
    {
        public string Name { get; set; } = string.Empty;
        public string Value { get; set; } = string.Empty;
    }
}
