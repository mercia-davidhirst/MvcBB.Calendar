using System.Data;
using Dapper;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MvcBB.ModKit;

namespace MvcBB.Calendar.Api
{
    public class CalendarMod : IApiMod
    {
        public const string ModId = "calendar";

        public string Id => ModId;
        public string Name => "Calendar";
        public string Version => "1.0.2";

        // Uses the layout.navbar and layout.toasts slots (ModKit 1.2.0) and
        // adds an admin page through IAppMod.GetAdminItems (ModKit 1.3.0).
        public string MinCoreVersion => "1.3.0";
        public string? MaxCoreVersion => null;
        public string? MinAppVersion => "1.6.3";

        public void ConfigureServices(IServiceCollection services, IConfiguration configuration)
        {
            var dataProvider = configuration["DataProvider"] ?? "InMemory";
            switch (dataProvider)
            {
                case "Sql":
                    services.AddScoped<ICalendarRepository, SqlCalendarRepository>();
                    break;
                case "PostgreSql":
                    services.AddScoped<ICalendarRepository, PostgreSqlCalendarRepository>();
                    break;
                default:
                    services.AddSingleton<CalendarInMemoryStore>();
                    services.AddSingleton<ICalendarRepository, InMemoryCalendarRepository>();
                    break;
            }
        }

        public async Task InstallAsync(IModInstallContext context)
        {
            switch (context.DataProvider)
            {
                case "Sql":
                    await (context.GetConnection() ?? throw new InvalidOperationException("Expected a SQL Server connection."))
                        .ExecuteAsync(SqlServerScript);
                    break;
                case "PostgreSql":
                    await (context.GetConnection() ?? throw new InvalidOperationException("Expected a PostgreSQL connection."))
                        .ExecuteAsync(PostgreSqlScript);
                    break;
                default:
                    // InMemory has no database to install into - CalendarInMemoryStore starts empty.
                    break;
            }
        }

        // Author and RSVP member columns reference core's Users table without a
        // cascade: core anonymizes accounts rather than deleting them, so a
        // member's events and answers stay put. RSVPs cascade from their
        // event, and deleting a category leaves its events uncategorised.
        //
        // Times are UTC. OccurrenceDate and RecurrenceUntil are the forum's
        // dates (its time zone, Admin > Settings), since that's what a member
        // picks and what identifies one occurrence of a repeating event.
        //
        // Visibility: 0 Public, 1 Private. Recurrence: 0 None, 1 Daily,
        // 2 Weekly, 3 Monthly, 4 Yearly. RSVP Status: 1 Going, 2 Maybe.
        // Stored as small numbers, never renumbered.

        internal const string SqlServerScript = @"
IF OBJECT_ID('dbo.Mod_Calendar_Categories') IS NULL
BEGIN
    CREATE TABLE dbo.Mod_Calendar_Categories
    (
        Id        INT IDENTITY(1,1) NOT NULL,
        Name      NVARCHAR(50)      NOT NULL,
        Colour    CHAR(7)           NOT NULL,
        SortOrder INT               NOT NULL CONSTRAINT DF_Mod_Calendar_Categories_SortOrder DEFAULT (0),
        CONSTRAINT PK_Mod_Calendar_Categories PRIMARY KEY CLUSTERED (Id)
    );
END;

IF OBJECT_ID('dbo.Mod_Calendar_Events') IS NULL
BEGIN
    CREATE TABLE dbo.Mod_Calendar_Events
    (
        Id                 INT IDENTITY(1,1) NOT NULL,
        AuthorUserId       INT                NOT NULL,
        Title              NVARCHAR(200)      NOT NULL,
        Description        NVARCHAR(4000)     NOT NULL CONSTRAINT DF_Mod_Calendar_Events_Description DEFAULT (N''),
        Location           NVARCHAR(200)      NOT NULL CONSTRAINT DF_Mod_Calendar_Events_Location DEFAULT (N''),
        StartsAt           DATETIME2(0)       NOT NULL,
        EndsAt             DATETIME2(0)       NULL,
        IsAllDay           BIT                NOT NULL CONSTRAINT DF_Mod_Calendar_Events_IsAllDay DEFAULT (0),
        CategoryId         INT                NULL,
        Visibility         TINYINT            NOT NULL CONSTRAINT DF_Mod_Calendar_Events_Visibility DEFAULT (0),
        AllowRsvp          BIT                NOT NULL CONSTRAINT DF_Mod_Calendar_Events_AllowRsvp DEFAULT (1),
        Capacity           INT                NULL,
        Recurrence         TINYINT            NOT NULL CONSTRAINT DF_Mod_Calendar_Events_Recurrence DEFAULT (0),
        RecurrenceInterval INT                NOT NULL CONSTRAINT DF_Mod_Calendar_Events_RecurrenceInterval DEFAULT (1),
        RecurrenceUntil    DATE               NULL,
        CreatedAt          DATETIME2(3)       NOT NULL CONSTRAINT DF_Mod_Calendar_Events_CreatedAt DEFAULT (SYSUTCDATETIME()),
        UpdatedAt          DATETIME2(3)       NOT NULL CONSTRAINT DF_Mod_Calendar_Events_UpdatedAt DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT PK_Mod_Calendar_Events PRIMARY KEY CLUSTERED (Id),
        CONSTRAINT FK_Mod_Calendar_Events_Author FOREIGN KEY (AuthorUserId) REFERENCES dbo.Users (Id),
        CONSTRAINT FK_Mod_Calendar_Events_Category FOREIGN KEY (CategoryId) REFERENCES dbo.Mod_Calendar_Categories (Id) ON DELETE SET NULL,
        CONSTRAINT CK_Mod_Calendar_Events_Visibility CHECK (Visibility BETWEEN 0 AND 1),
        CONSTRAINT CK_Mod_Calendar_Events_Recurrence CHECK (Recurrence BETWEEN 0 AND 4),
        CONSTRAINT CK_Mod_Calendar_Events_RecurrenceInterval CHECK (RecurrenceInterval BETWEEN 1 AND 99),
        CONSTRAINT CK_Mod_Calendar_Events_Capacity CHECK (Capacity IS NULL OR Capacity > 0)
    );

    CREATE NONCLUSTERED INDEX IX_Mod_Calendar_Events_StartsAt ON dbo.Mod_Calendar_Events (StartsAt);
    CREATE NONCLUSTERED INDEX IX_Mod_Calendar_Events_Recurring ON dbo.Mod_Calendar_Events (Recurrence, RecurrenceUntil) WHERE Recurrence <> 0;
    CREATE NONCLUSTERED INDEX IX_Mod_Calendar_Events_AuthorUserId ON dbo.Mod_Calendar_Events (AuthorUserId, CreatedAt DESC);
    CREATE NONCLUSTERED INDEX IX_Mod_Calendar_Events_CategoryId ON dbo.Mod_Calendar_Events (CategoryId);
END;

IF OBJECT_ID('dbo.Mod_Calendar_Rsvps') IS NULL
BEGIN
    CREATE TABLE dbo.Mod_Calendar_Rsvps
    (
        EventId         INT          NOT NULL,
        OccurrenceDate  DATE         NOT NULL,
        UserId          INT          NOT NULL,
        Status          TINYINT      NOT NULL,
        ReminderMinutes INT          NULL,
        CreatedAt       DATETIME2(3) NOT NULL CONSTRAINT DF_Mod_Calendar_Rsvps_CreatedAt DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT PK_Mod_Calendar_Rsvps PRIMARY KEY CLUSTERED (EventId, OccurrenceDate, UserId),
        CONSTRAINT FK_Mod_Calendar_Rsvps_Event FOREIGN KEY (EventId) REFERENCES dbo.Mod_Calendar_Events (Id) ON DELETE CASCADE,
        CONSTRAINT FK_Mod_Calendar_Rsvps_User FOREIGN KEY (UserId) REFERENCES dbo.Users (Id),
        CONSTRAINT CK_Mod_Calendar_Rsvps_Status CHECK (Status BETWEEN 1 AND 2)
    );

    CREATE NONCLUSTERED INDEX IX_Mod_Calendar_Rsvps_UserId ON dbo.Mod_Calendar_Rsvps (UserId, OccurrenceDate);
END;

IF OBJECT_ID('dbo.Mod_Calendar_Settings') IS NULL
BEGIN
    CREATE TABLE dbo.Mod_Calendar_Settings
    (
        Name  NVARCHAR(50)  NOT NULL,
        Value NVARCHAR(200) NOT NULL,
        CONSTRAINT PK_Mod_Calendar_Settings PRIMARY KEY CLUSTERED (Name)
    );
END;";

        internal const string PostgreSqlScript = @"
CREATE TABLE IF NOT EXISTS public.mod_calendar_categories
(
    id         INTEGER GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    name       VARCHAR(50) NOT NULL,
    colour     CHAR(7)     NOT NULL,
    sort_order INTEGER     NOT NULL DEFAULT 0
);

CREATE TABLE IF NOT EXISTS public.mod_calendar_events
(
    id                  INTEGER GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    author_user_id      INTEGER       NOT NULL REFERENCES public.users (id),
    title               VARCHAR(200)  NOT NULL,
    description         VARCHAR(4000) NOT NULL DEFAULT '',
    location            VARCHAR(200)  NOT NULL DEFAULT '',
    starts_at           TIMESTAMP(0)  NOT NULL,
    ends_at             TIMESTAMP(0)  NULL,
    is_all_day          BOOLEAN       NOT NULL DEFAULT FALSE,
    category_id         INTEGER       NULL REFERENCES public.mod_calendar_categories (id) ON DELETE SET NULL,
    visibility          SMALLINT      NOT NULL DEFAULT 0 CHECK (visibility BETWEEN 0 AND 1),
    allow_rsvp          BOOLEAN       NOT NULL DEFAULT TRUE,
    capacity            INTEGER       NULL CHECK (capacity IS NULL OR capacity > 0),
    recurrence          SMALLINT      NOT NULL DEFAULT 0 CHECK (recurrence BETWEEN 0 AND 4),
    recurrence_interval INTEGER       NOT NULL DEFAULT 1 CHECK (recurrence_interval BETWEEN 1 AND 99),
    recurrence_until    DATE          NULL,
    created_at          TIMESTAMP(3)  NOT NULL DEFAULT (NOW() AT TIME ZONE 'utc'),
    updated_at          TIMESTAMP(3)  NOT NULL DEFAULT (NOW() AT TIME ZONE 'utc')
);

CREATE INDEX IF NOT EXISTS ix_mod_calendar_events_starts_at ON public.mod_calendar_events (starts_at);
CREATE INDEX IF NOT EXISTS ix_mod_calendar_events_recurring ON public.mod_calendar_events (recurrence, recurrence_until) WHERE recurrence <> 0;
CREATE INDEX IF NOT EXISTS ix_mod_calendar_events_author_user_id ON public.mod_calendar_events (author_user_id, created_at DESC);
CREATE INDEX IF NOT EXISTS ix_mod_calendar_events_category_id ON public.mod_calendar_events (category_id);

CREATE TABLE IF NOT EXISTS public.mod_calendar_rsvps
(
    event_id         INTEGER      NOT NULL REFERENCES public.mod_calendar_events (id) ON DELETE CASCADE,
    occurrence_date  DATE         NOT NULL,
    user_id          INTEGER      NOT NULL REFERENCES public.users (id),
    status           SMALLINT     NOT NULL CHECK (status BETWEEN 1 AND 2),
    reminder_minutes INTEGER      NULL,
    created_at       TIMESTAMP(3) NOT NULL DEFAULT (NOW() AT TIME ZONE 'utc'),
    PRIMARY KEY (event_id, occurrence_date, user_id)
);

CREATE INDEX IF NOT EXISTS ix_mod_calendar_rsvps_user_id ON public.mod_calendar_rsvps (user_id, occurrence_date);

CREATE TABLE IF NOT EXISTS public.mod_calendar_settings
(
    name  VARCHAR(50)  PRIMARY KEY,
    value VARCHAR(200) NOT NULL
);";

        /// <summary>Setting names in the settings table.</summary>
        internal static class SettingNames
        {
            public const string GuestsCanView = "GuestsCanView";
            public const string WhoCanPost = "WhoCanPost";
            public const string FirstDayOfWeek = "FirstDayOfWeek";
            public const string ShowBirthdays = "ShowBirthdays";
        }

        /// <summary>Builds settings from stored name/value rows; anything missing keeps its default.</summary>
        internal static CalendarSettings SettingsFrom(IEnumerable<(string Name, string Value)> rows)
        {
            var settings = new CalendarSettings();
            foreach (var (name, value) in rows)
            {
                switch (name)
                {
                    case SettingNames.GuestsCanView:
                        settings.GuestsCanView = value == "1";
                        break;
                    case SettingNames.WhoCanPost:
                        if (int.TryParse(value, out var policy) && Enum.IsDefined(typeof(PostingPolicy), policy))
                            settings.WhoCanPost = (PostingPolicy)policy;
                        break;
                    case SettingNames.ShowBirthdays:
                        settings.ShowBirthdays = value != "0";
                        break;
                    case SettingNames.FirstDayOfWeek:
                        if (int.TryParse(value, out var day) && IsAllowedFirstDay((DayOfWeek)day))
                            settings.FirstDayOfWeek = (DayOfWeek)day;
                        break;
                }
            }
            return settings;
        }

        internal static IEnumerable<(string Name, string Value)> RowsFrom(CalendarSettings settings)
        {
            yield return (SettingNames.GuestsCanView, settings.GuestsCanView ? "1" : "0");
            yield return (SettingNames.WhoCanPost, ((int)settings.WhoCanPost).ToString(System.Globalization.CultureInfo.InvariantCulture));
            yield return (SettingNames.FirstDayOfWeek, ((int)settings.FirstDayOfWeek).ToString(System.Globalization.CultureInfo.InvariantCulture));
            yield return (SettingNames.ShowBirthdays, settings.ShowBirthdays ? "1" : "0");
        }

        /// <summary>The month grid starts on Monday or Sunday.</summary>
        internal static bool IsAllowedFirstDay(DayOfWeek day) => day is DayOfWeek.Monday or DayOfWeek.Sunday;
    }
}
