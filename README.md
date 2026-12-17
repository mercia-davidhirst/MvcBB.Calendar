# MvcBB Calendar

An events calendar mod for MvcBB, built against MvcBB's mod framework
(`MvcBB.ModKit`). Members post events (watch-alongs, meetups, conventions,
anything with a date), say whether they're going, and get reminded before
they start. Lives in its own solution, separate from MvcBB's core codebase.

Requires MvcBB.ModKit **1.3.0** or later: it uses core's view slots
(including the alert slots) and adds an admin page through
`IAppMod.GetAdminItems`. Members' birthdays need MvcBB 1.4.0's profile
birthday (the `Users` birthday columns); on an older database the calendar
works as before and simply shows no birthdays.

## Architecture

- **MvcBB.Calendar.Api** - the API-side half: data access, repeat rules,
  permission rules, word filtering, and the HTTP endpoints MvcBB.App's side
  calls. Implements `IApiMod`, so MvcBB.API discovers it, registers its
  endpoints, and installs its database schema automatically once the built
  assembly is placed in MvcBB.API's `Mods/` folder.
- **MvcBB.Calendar.App** - the calendar pages, forms and admin page, as a
  Razor Class Library. Implements `IAppMod`, so MvcBB.App discovers it,
  registers its controllers and precompiled views, adds its "Calendar" nav
  link and admin page, and renders into core's view slots once its built
  assembly is placed in MvcBB.App's `Mods/` folder.
- **MvcBB.Calendar.Tests** - xUnit tests for the API's rules (repeats across
  clock changes, visibility, who can post and edit, RSVPs and capacity,
  reminders, categories, settings) against the in-memory provider, plus the
  App's helpers (display text, the form, the .ics file).

Both mod projects depend only on `MvcBB.ModKit` and `MvcBB.Shared` (plus, for
the API, MvcBB's own connection-factory projects for direct database access).
Core features are reused through `MvcBB.Shared`:
- **Time zone**: every time is stored in UTC and shown in the forum's own
  time zone (Admin > Settings > Time Zone), through core's `ForumTimeZone`.
  Members type times in that zone. Times are shown in the site's own time
  format, so a 12-hour site shows "8:00 PM".
- **BBCode and smilies**: descriptions are rendered with core's
  `IBBCodeService`, which HTML-encodes everything before applying tags. The
  form uses core's own BBCode toolbar.
- **Word filter**: titles, descriptions and locations go through core's word
  filter before they're saved, exactly as core filters posts.

## Functionality

### The calendar
- The **Calendar** page (nav link) shows a month as a grid, with previous,
  next and today buttons, a category filter and a colour legend. Below the
  grid, the month's events are listed day by day. On phones only the list
  shows.
- Each event in the grid shows its time (or a coloured bar for all-day and
  multi-day events), its category colour, a lock if it's private, and a tick
  if the member is going. A day with more than three events links to that
  day in the list.
- Weeks start on Monday or Sunday, as an Administrator chooses.

### Events
- **Add an event** from the calendar, a day's plus button or the home page
  card: a title, a date, a start time (or all day), an optional end time or
  last day, where it is, a category, and a BBCode description.
- An end time earlier than the start (22:00 to 01:00) runs into the next day.
  An event can last up to 31 days.
- **Repeats**: daily, weekly, monthly or yearly, every 1 to 99 of them, with
  an optional last date. Each repeat keeps the first one's wall-clock time,
  so a weekly 8pm watch-along stays at 8pm when the clocks change. A monthly
  event on the 31st falls on the last day of shorter months.
- **Private events** are personal reminders: only their author sees them,
  not even staff, and they don't take RSVPs.
- Each event page shows its date and time, how it repeats, where, who added
  it, the description, and the next five repeats.
- **Add to my calendar** downloads that occurrence as an .ics file, for
  Google Calendar, Outlook or Apple Calendar.

### Birthdays
- Members who've given their birthday on their profile (day and month, year
  optional) appear on the calendar on that day every year: "Ada's birthday",
  or "Ada's 30th birthday" when they gave a year. A 29 February birthday
  shows on 28 February in other years. Anonymized accounts never show.
- In the month grid a day's birthdays take one line ("2 birthdays"), and the
  list under it names each member, linking to their profile. Filtering by a
  category hides birthdays.
- The home page card wishes today's birthday members a happy birthday.
- Administrators can turn birthdays off. Guests see them only when the
  calendar is open to guests.

### RSVPs and reminders
- On a public event that takes RSVPs, members answer **Going** or **Maybe**
  for each occurrence (each week of a weekly event separately), and can take
  the answer back. The event page lists who's going and who might.
- An event can have a number of **places**. Once that many are going, "Going"
  closes; "Maybe" still works. RSVPs close when the occurrence ends.
- With an answer, a member can ask for a **reminder** 15 minutes, 1 hour or
  1 day before. Reminders pop up as a toast on whatever page of the site the
  member is on once the time comes, once per browser. They're in-site only:
  the mod doesn't send emails.
- **My events** lists what the member is going to (or might), soonest first,
  and the events they added.
- If a one-off event moves to another day, its RSVPs move with it.

### Who can do what

| | Author | Other members | Moderators | Administrators |
| --- | --- | --- | --- | --- |
| See public events | Yes | Yes | Yes | Yes |
| See a private event | Yes | No | No | No |
| Add a private event | Yes | Yes | Yes | Yes |
| Add a public event | Unless only staff may | Unless only staff may | Yes | Yes |
| Edit or delete a public event | Yes | No | Yes | Yes |
| Switch an event between public and private | Yes | No | No | No |
| RSVP | Yes | Yes | Yes | Yes |
| Manage categories and settings | No | No | No | Yes |

Guests see nothing unless an Administrator lets them see public events (and
who's going). They can't add events or RSVP.

### Administration
The **Calendar** admin page is reached from all of core's admin entry points:
a card on the Admin Dashboard, an item in the navbar's Admin dropdown, and a
link in the admin sidebar. It has:
- **Who can add public events**: every member (the default), or moderators
  and administrators only.
- **Guests can see public events**: off by default.
- **Weeks start on** Monday (the default) or Sunday.
- **Show members' birthdays**: on by default.
- **Categories**: a name, a colour and an order. Deleting one keeps its
  events, uncategorised.

### On core pages (view slots)
- **Stylesheet** (`layout.head`): the mod's `calendar.css`, embedded in the DLL
  and served by MvcBB.App at `/_mods/calendar/css/calendar.css`. It includes
  rules for core's dark scheme.
- **Upcoming events card** (`home.right`): the next 5 events in the next two
  months that haven't ended, with links to add an event and to the calendar.
  Cached for a minute per member. Guests see it only when the calendar is
  open to them. When the cache is cold the card makes its calls in parallel
  rather than one after another, and the parts that are the same for every
  viewer are cached once for everyone: the forum date and birthdays setting
  for up to ten minutes (never past the forum's midnight, so the date rolls
  over on time), and the day's birthdays for ten. A change to the birthdays
  setting can therefore take up to ten minutes to show on the card.
- **Reminders** (`layout.navbar` and `layout.toasts`), signed-in members: a
  calendar icon whose badge counts the member's events (going or maybe)
  starting in the next 24 hours, linking to My events, and the reminder
  toasts. `calendar-reminders.js` (embedded and served like the stylesheet)
  polls `/Calendar/Reminders` every minute.

## Data providers

Supports all three of MvcBB's data providers - SQL Server, PostgreSQL, and the
in-memory provider used for local development - following whichever
`DataProvider` MvcBB.API itself is configured with. Schema for SQL Server and
PostgreSQL is created automatically (idempotently, safe to redeploy) the first
time the mod runs against a database that doesn't have it yet, and upgraded
whenever the mod's `Version` changes.

| SQL Server | PostgreSQL | Holds |
| --- | --- | --- |
| `dbo.Mod_Calendar_Categories` | `public.mod_calendar_categories` | Id, Name, Colour, SortOrder |
| `dbo.Mod_Calendar_Events` | `public.mod_calendar_events` | Id, AuthorUserId, Title, Description, Location, StartsAt, EndsAt, IsAllDay, CategoryId, Visibility, AllowRsvp, Capacity, Recurrence, RecurrenceInterval, RecurrenceUntil, CreatedAt, UpdatedAt |
| `dbo.Mod_Calendar_Rsvps` | `public.mod_calendar_rsvps` | EventId, OccurrenceDate, UserId (together the primary key), Status, ReminderMinutes, CreatedAt |
| `dbo.Mod_Calendar_Settings` | `public.mod_calendar_settings` | Name, Value |

StartsAt, EndsAt and CreatedAt are UTC. OccurrenceDate and RecurrenceUntil are
the forum's own dates (its time zone), since that's what identifies one
occurrence of a repeating event. Repeats are worked out when the calendar is
read, not stored. Visibility is 0 Public, 1 Private; Recurrence 0 None,
1 Daily, 2 Weekly, 3 Monthly, 4 Yearly; RSVP Status 1 Going, 2 Maybe (all
checked by constraints). RSVPs cascade from their event; deleting a category
sets its events' CategoryId to null. Author and member columns reference
core's `Users` table without a cascade: core anonymizes accounts rather than
deleting them. Birthdays aren't stored by the mod: they're read from core's
`Users` table (`BirthDay`, `BirthMonth`, `BirthYear`) when the calendar is
shown.

## Security

- **Rules enforced by the API.** Every permission in the table above is
  checked in the API (`CalendarAccess`), not just by hiding buttons. A private
  event is reported as not found to anyone but its author.
- **Guests.** The read endpoints answer guests only when the calendar is open
  to them; otherwise they get 401 and the App sends them to log in. Writes
  always need a signed-in member, and the App calls the API with the member's
  own token, never a shared or service token.
- **Capacity under races.** "Going" is checked against the number of places
  while holding a lock on the event's row (`UPDLOCK` on SQL Server,
  `FOR UPDATE` on PostgreSQL), so two members can't both take the last place.
- **CSRF and XSS.** Every form post carries an antiforgery token. BBCode goes
  through core's encoding renderer; everything else is encoded by Razor.
  Category colours are checked as `#rrggbb` both when saved and when put in a
  style attribute. Reminder toasts set text with `textContent`.
- **Rate limit.** A member can add 10 events per 10 minutes, counted in memory,
  so it resets when MvcBB.App restarts.

## Installing

1. Build the solution (`dotnet build MvcBB.Calendar.slnx`), and optionally run
   the tests (`dotnet test MvcBB.Calendar.slnx`).
2. Copy `MvcBB.Calendar.Api.dll` into MvcBB.API's own `Mods/` folder (next to
   its other build output), and `MvcBB.Calendar.App.dll` into MvcBB.App's
   `Mods/` folder.
3. Restart both processes, so each discovers the new mod and (for the API)
   installs its schema.
4. Sign in as an Administrator, open the Mods page, and enable "Calendar".
   It can be disabled again the same way at any time, with no restart
   required either way. While disabled, its pages, admin links, home card,
   reminders and stylesheet all disappear (within about 10 seconds); its data
   is kept.
5. Optionally, open Admin > Calendar to add categories and choose who can
   post.

### Optional: connect to the API over loopback

The Calendar App's API client honours the forum's own loopback settings (same
`Api` section as `Api:BaseUrl`), so one setting covers both. See "Connecting
to the API over loopback" in the MvcBB README for the settings
(`Api:UseLoopback`, default `false`, and the optional `Api:LoopbackAddress`),
the IIS binding requirements and how to verify. The Calendar's connections log
under the category `MvcBB.Calendar.ApiLoopback`. This needs MvcBB 1.6.3 or
later (its declared `MinAppVersion`, from v1.0.2).

## Release history

### v1.0.2 (latest)

Changes:

- **Optional loopback connection to the API.** When MvcBB.App and MvcBB.API run on
  the same server and the App reaches the API through its public address (for
  example behind a CDN proxy), set `Api:UseLoopback` to `true` in MvcBB.App's
  configuration (default `false`, so nothing changes unless you turn it on) to
  open the connection to this machine instead; `Api:LoopbackAddress` (default
  `127.0.0.1`) can name a different local IP. The URL, Host header and
  certificate validation are unchanged, and a failed local connect falls back to
  a normal one. These are the forum's own settings, so one setting covers every
  mod that uses them. See "Connecting to the API over loopback" in the MvcBB
  README for the IIS binding requirements and how to verify; log category
  `MvcBB.Calendar.ApiLoopback`. It needs MvcBB 1.6.3 or later (its declared `MinAppVersion`,
  which includes the `LoopbackConnector` helper in `MvcBB.Shared`), and the App
  DLL rebuilt against it. The API DLL is unchanged apart from its version.

Upgrading from v1.0.1: deploy both DLLs (the API's only change is its version).

### v1.0.1

Fixes:

- **The home page card is faster when its cache is cold.** The upcoming
  events card (`home.right`) used to make its API calls one after another
  (upcoming events, calendar info, then birthdays, then the site's date and
  time formats), so a cold request could take several hundred milliseconds
  and trigger a slow-slot warning. It now makes them concurrently, and caches
  the parts that are the same for every viewer once for everyone: the forum
  date and birthdays setting for up to ten minutes (never past the forum's
  midnight, so the date rolls over on time), and the day's birthdays for ten
  minutes. Each member's own upcoming list is still cached for a minute. A
  change to the birthdays setting can take up to ten minutes to show on the
  card.
- The calendar info response now includes the forum's current date and time
  (`Now`), which the card uses to expire its cache at midnight.

Upgrading from v1.0.0: deploy both `MvcBB.Calendar.Api.dll` and
`MvcBB.Calendar.App.dll`. No database or configuration changes are required.
If only the App is updated, the card still works but caches for a flat ten
minutes instead of stopping at midnight.

### v1.0.0

Initial release: the calendar with recurring events, categories, public and
private events, member birthdays, RSVPs and reminders, the Admin > Calendar
page, and the home page card, for SQL Server, PostgreSQL and the in-memory
provider.
