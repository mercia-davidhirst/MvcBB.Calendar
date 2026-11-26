using MvcBB.Calendar.Api;
using static MvcBB.Calendar.Tests.ApiTestHarness;

namespace MvcBB.Calendar.Tests;

public class CalendarControllerTests
{
    private static readonly DateTime March = new(2026, 3, 1);
    private static readonly DateTime April = new(2026, 4, 1);

    // ---- Adding and finding events ----

    [Fact]
    public void NewEvent_ShowsInItsMonth_InForumTime_WithTheWordFilterApplied()
    {
        var h = new ApiTestHarness();
        h.AddWordFilter("darn", "****");
        var created = h.Create(Event("A darn good watch-along", new DateTime(2026, 3, 10), new TimeSpan(20, 0, 0), new TimeSpan(22, 30, 0)));

        Assert.Equal("A **** good watch-along", created.Title);
        Assert.Equal("Organiser", created.AuthorUsername);
        // London is on GMT in early March, so 20:00 there is 20:00 UTC.
        Assert.Equal(new DateTime(2026, 3, 10, 20, 0, 0), created.StartsAt);
        Assert.Equal(new DateTime(2026, 3, 10, 20, 0, 0), created.LocalStartsAt);
        Assert.Equal(new DateTime(2026, 3, 10, 22, 30, 0), created.LocalEndsAt);

        var march = h.Occurrences(MemberId, March, April);
        var only = Assert.Single(march);
        Assert.Equal(created.Id, only.Event.Id);
        Assert.Equal(new DateTime(2026, 3, 10), only.Date);
        Assert.Empty(h.Occurrences(MemberId, April, April.AddMonths(1)));
    }

    [Fact]
    public void CreateEvent_ChecksDatesAndTimes()
    {
        var h = new ApiTestHarness();
        var author = h.As(AuthorId);

        var noTitle = Event("   ");
        Assert.Equal(400, StatusOf(author.CreateEvent(noTitle)));

        var noTime = Event();
        noTime.StartTime = null;
        Assert.Equal(400, StatusOf(author.CreateEvent(noTime)));

        var endsBeforeStart = Event();
        endsBeforeStart.EndDate = new DateTime(2026, 3, 9);
        Assert.Equal(400, StatusOf(author.CreateEvent(endsBeforeStart)));

        var tooLong = Event();
        tooLong.IsAllDay = true;
        tooLong.EndDate = new DateTime(2026, 5, 1);
        Assert.Equal(400, StatusOf(author.CreateEvent(tooLong)));

        var badCategory = Event();
        badCategory.CategoryId = 999;
        Assert.Equal(400, StatusOf(author.CreateEvent(badCategory)));
    }

    [Fact]
    public void EndTimeBeforeStartTime_RunsIntoTheNextDay_AndShowsOnBothDays()
    {
        var h = new ApiTestHarness();
        var late = h.Create(Event("Late show", new DateTime(2026, 3, 13), new TimeSpan(22, 0, 0), new TimeSpan(1, 0, 0)));

        Assert.Equal(new DateTime(2026, 3, 14, 1, 0, 0), late.LocalEndsAt);
        Assert.Single(h.Occurrences(MemberId, new DateTime(2026, 3, 14), new DateTime(2026, 3, 15)));
    }

    [Fact]
    public void AllDayEvents_SpanTheirDays()
    {
        var h = new ApiTestHarness();
        var request = Event("Convention");
        request.IsAllDay = true;
        request.StartTime = null;
        request.StartDate = new DateTime(2026, 3, 20);
        request.EndDate = new DateTime(2026, 3, 22);
        var convention = h.Create(request);

        Assert.True(convention.IsAllDay);
        Assert.Equal(new DateTime(2026, 3, 20), convention.LocalStartsAt);
        Assert.Equal(new DateTime(2026, 3, 23), convention.LocalEndsAt);
        Assert.Single(h.Occurrences(MemberId, new DateTime(2026, 3, 22), new DateTime(2026, 3, 23)));
        Assert.Empty(h.Occurrences(MemberId, new DateTime(2026, 3, 23), new DateTime(2026, 3, 24)));
    }

    // ---- Repeats ----

    [Fact]
    public void WeeklyEvent_KeepsItsWallClockTime_AcrossTheClockChange()
    {
        var h = new ApiTestHarness();
        var request = Event("Sunday watch-along", new DateTime(2026, 3, 22), new TimeSpan(20, 0, 0));
        request.Recurrence = RecurrenceFrequency.Weekly;
        h.Create(request);

        var occurrences = h.Occurrences(MemberId, new DateTime(2026, 3, 20), new DateTime(2026, 4, 10));
        Assert.Equal(new[] { new DateTime(2026, 3, 22), new DateTime(2026, 3, 29), new DateTime(2026, 4, 5) }, occurrences.Select(o => o.Date));
        Assert.All(occurrences, o => Assert.Equal(new TimeSpan(20, 0, 0), o.LocalStartsAt.TimeOfDay));
        // The clocks go forward on 29 March: 20:00 in London is then 19:00 UTC.
        Assert.Equal(new DateTime(2026, 3, 22, 20, 0, 0), occurrences[0].StartsAt);
        Assert.Equal(new DateTime(2026, 3, 29, 19, 0, 0), occurrences[1].StartsAt);
    }

    [Fact]
    public void MonthlyEventOnThe31st_FallsOnTheLastDayOfShorterMonths()
    {
        var h = new ApiTestHarness();
        var request = Event("Month-end meetup", new DateTime(2026, 1, 31));
        request.Recurrence = RecurrenceFrequency.Monthly;
        h.Create(request);

        Assert.Equal(new DateTime(2026, 2, 28), Assert.Single(h.Occurrences(MemberId, new DateTime(2026, 2, 1), new DateTime(2026, 3, 1))).Date);
        Assert.Equal(new DateTime(2026, 3, 31), Assert.Single(h.Occurrences(MemberId, March, April)).Date);
        Assert.Equal(new DateTime(2026, 4, 30), Assert.Single(h.Occurrences(MemberId, April, new DateTime(2026, 5, 1))).Date);
    }

    [Fact]
    public void Repeats_StopAfterTheirUntilDate_AndHonourTheInterval()
    {
        var h = new ApiTestHarness();
        var request = Event("Fortnightly", new DateTime(2026, 3, 2));
        request.Recurrence = RecurrenceFrequency.Weekly;
        request.RecurrenceInterval = 2;
        request.RecurrenceUntil = new DateTime(2026, 3, 31);
        h.Create(request);

        var dates = h.Occurrences(MemberId, March, new DateTime(2026, 4, 30)).Select(o => o.Date);
        Assert.Equal(new[] { new DateTime(2026, 3, 2), new DateTime(2026, 3, 16), new DateTime(2026, 3, 30) }, dates);
    }

    [Fact]
    public void EventPage_WithoutADate_ShowsTheNextOccurrence_AndTheOnesAfter()
    {
        var h = new ApiTestHarness();
        var request = Event("Weekly", new DateTime(2026, 2, 2));
        request.Recurrence = RecurrenceFrequency.Weekly;
        var weekly = h.Create(request);

        var details = Value(h.As(MemberId).GetEvent(weekly.Id));
        Assert.Equal(new DateTime(2026, 3, 2), details.Occurrence.Date); // "now" is 1 March
        Assert.Equal(5, details.NextOccurrences.Count);
        Assert.Equal(new DateTime(2026, 3, 9), details.NextOccurrences[0].Date);

        Assert.Equal(404, StatusOf(h.As(MemberId).GetEvent(weekly.Id, new DateTime(2026, 3, 3))));
    }

    // ---- Who can see and do what ----

    [Fact]
    public void PrivateEvents_AreSeenOnlyByTheirAuthor()
    {
        var h = new ApiTestHarness();
        var request = Event("Dentist");
        request.Visibility = EventVisibility.Private;
        request.AllowRsvp = true;
        var mine = h.Create(request);

        Assert.False(mine.AllowRsvp); // private events never take RSVPs
        Assert.Single(h.Occurrences(AuthorId, March, April));
        Assert.Empty(h.Occurrences(MemberId, March, April));
        Assert.Empty(h.Occurrences(AdminId, March, April));
        Assert.Equal(404, StatusOf(h.As(AdminId).GetEvent(mine.Id)));
        Assert.Equal(404, StatusOf(h.As(AdminId).DeleteEvent(mine.Id)));
    }

    [Fact]
    public void Guests_SeeTheCalendarOnlyWhenAllowed()
    {
        var h = new ApiTestHarness();
        var created = h.Create();

        Assert.Equal(401, StatusOf(h.As(null).GetOccurrences(March, April)));
        Assert.Equal(401, StatusOf(h.As(null).GetEvent(created.Id)));

        Assert.Equal(204, StatusOf(h.As(AdminId).SaveSettings(new SaveSettingsRequest { GuestsCanView = true, WhoCanPost = PostingPolicy.Members })));
        Assert.Single(h.Occurrences(null, March, April));
        Assert.Equal(200, StatusOf(h.As(null).GetEvent(created.Id)));
        Assert.False(Value(h.As(null).GetInfo()).CanPost);
    }

    [Fact]
    public void WhenOnlyStaffMayPost_MembersCanStillAddPrivateEvents()
    {
        var h = new ApiTestHarness();
        h.As(AdminId).SaveSettings(new SaveSettingsRequest { WhoCanPost = PostingPolicy.Staff });

        Assert.Equal(403, StatusOf(h.As(MemberId).CreateEvent(Event())));
        Assert.False(Value(h.As(MemberId).GetInfo()).CanPostPublic);

        var privateOne = Event();
        privateOne.Visibility = EventVisibility.Private;
        Assert.Equal(201, StatusOf(h.As(MemberId).CreateEvent(privateOne)));
        Assert.Equal(201, StatusOf(h.As(ModeratorId).CreateEvent(Event())));
    }

    [Fact]
    public void AuthorsAndStaff_CanEditAndDeletePublicEvents_OtherMembersCant()
    {
        var h = new ApiTestHarness();
        var created = h.Create();

        Assert.Equal(403, StatusOf(h.As(MemberId).UpdateEvent(created.Id, Event("Hijacked"))));
        Assert.Equal(403, StatusOf(h.As(MemberId).DeleteEvent(created.Id)));
        Assert.Equal("Renamed", Value(h.As(ModeratorId).UpdateEvent(created.Id, Event("Renamed"))).Title);

        // Staff can't switch someone else's event to private.
        var makePrivate = Event("Renamed");
        makePrivate.Visibility = EventVisibility.Private;
        Assert.Equal(403, StatusOf(h.As(AdminId).UpdateEvent(created.Id, makePrivate)));

        Assert.False(Value(h.As(MemberId).GetEvent(created.Id)).Permissions.CanEdit);
        Assert.True(Value(h.As(AuthorId).GetEvent(created.Id)).Permissions.CanEdit);
        Assert.Equal(204, StatusOf(h.As(AuthorId).DeleteEvent(created.Id)));
        Assert.Empty(h.Occurrences(MemberId, March, April));
    }

    // ---- RSVPs ----

    [Fact]
    public void Rsvps_AreCounted_AndGoingClosesWhenFull()
    {
        var h = new ApiTestHarness();
        var request = Event();
        request.Capacity = 1;
        var created = h.Create(request);
        var date = new DateTime(2026, 3, 10);

        Assert.Equal(200, StatusOf(h.Rsvp(created.Id, date, RsvpStatus.Going, MemberId)));
        Assert.Equal(409, StatusOf(h.Rsvp(created.Id, date, RsvpStatus.Going, AdminId)));
        Assert.Equal(200, StatusOf(h.Rsvp(created.Id, date, RsvpStatus.Maybe, AdminId)));
        // Answering Going again when you're already in doesn't count you twice.
        Assert.Equal(200, StatusOf(h.Rsvp(created.Id, date, RsvpStatus.Going, MemberId)));

        var details = Value(h.As(AdminId).GetEvent(created.Id, date));
        Assert.Equal(1, details.Occurrence.GoingCount);
        Assert.Equal(1, details.Occurrence.MaybeCount);
        Assert.Equal(RsvpStatus.Maybe, details.Occurrence.ViewerRsvp);
        Assert.True(details.Permissions.IsFull);
        Assert.Equal(new[] { "Attendee", "Keeper" }, details.Attendees.Select(a => a.Username));

        // Taking an answer back frees the place.
        h.Rsvp(created.Id, date, null, MemberId);
        Assert.Equal(200, StatusOf(h.Rsvp(created.Id, date, RsvpStatus.Going, AdminId)));
    }

    [Fact]
    public void Rsvps_AreRefused_ForTheWrongDay_ForOverEvents_AndWhenTurnedOff()
    {
        var h = new ApiTestHarness();
        var created = h.Create();

        Assert.Equal(400, StatusOf(h.Rsvp(created.Id, new DateTime(2026, 3, 11), RsvpStatus.Going)));
        Assert.Equal(400, StatusOf(h.Rsvp(created.Id, new DateTime(2026, 3, 10), RsvpStatus.Going, reminder: 7)));

        h.Now = new DateTime(2026, 3, 11, 9, 0, 0, DateTimeKind.Utc);
        Assert.Equal(409, StatusOf(h.Rsvp(created.Id, new DateTime(2026, 3, 10), RsvpStatus.Going)));

        var noRsvps = Event("Just a date", new DateTime(2026, 3, 20));
        noRsvps.AllowRsvp = false;
        var plain = h.Create(noRsvps);
        Assert.Equal(400, StatusOf(h.Rsvp(plain.Id, new DateTime(2026, 3, 20), RsvpStatus.Going)));
    }

    [Fact]
    public void MovingAOneOffEvent_CarriesItsRsvpsWithIt()
    {
        var h = new ApiTestHarness();
        var created = h.Create();
        h.Rsvp(created.Id, new DateTime(2026, 3, 10), RsvpStatus.Going);

        h.As(AuthorId).UpdateEvent(created.Id, Event(date: new DateTime(2026, 3, 12)));

        var details = Value(h.As(MemberId).GetEvent(created.Id));
        Assert.Equal(new DateTime(2026, 3, 12), details.Occurrence.Date);
        Assert.Equal(1, details.Occurrence.GoingCount);
        Assert.Equal(RsvpStatus.Going, details.Occurrence.ViewerRsvp);
    }

    [Fact]
    public void RepeatingEvents_TakeRsvpsPerOccurrence()
    {
        var h = new ApiTestHarness();
        var request = Event("Weekly", new DateTime(2026, 3, 2));
        request.Recurrence = RecurrenceFrequency.Weekly;
        var weekly = h.Create(request);

        h.Rsvp(weekly.Id, new DateTime(2026, 3, 9), RsvpStatus.Going);

        var march = h.Occurrences(MemberId, March, April);
        Assert.Equal(1, march.Single(o => o.Date == new DateTime(2026, 3, 9)).GoingCount);
        Assert.Equal(RsvpStatus.Going, march.Single(o => o.Date == new DateTime(2026, 3, 9)).ViewerRsvp);
        Assert.All(march.Where(o => o.Date != new DateTime(2026, 3, 9)), o => Assert.Equal(0, o.GoingCount));
    }

    // ---- Reminders ----

    [Fact]
    public void Reminders_AreDueFromTheirLeadTime_UntilTheEventStarts()
    {
        var h = new ApiTestHarness();
        var created = h.Create(Event(date: new DateTime(2026, 3, 10), start: new TimeSpan(20, 0, 0)));
        h.Rsvp(created.Id, new DateTime(2026, 3, 10), RsvpStatus.Going, MemberId, reminder: 60);

        h.Now = new DateTime(2026, 3, 10, 18, 30, 0, DateTimeKind.Utc);
        var early = Value(h.As(MemberId).Reminders());
        Assert.Empty(early.Due);
        Assert.Equal(1, early.NextDayCount);

        h.Now = new DateTime(2026, 3, 10, 19, 15, 0, DateTimeKind.Utc);
        var due = Assert.Single(Value(h.As(MemberId).Reminders()).Due);
        Assert.Equal(created.Id, due.Event.Id);

        h.Now = new DateTime(2026, 3, 10, 20, 0, 0, DateTimeKind.Utc);
        Assert.Empty(Value(h.As(MemberId).Reminders()).Due);

        // My events lists it until it ends (no end time: until it starts).
        h.Now = new DateTime(2026, 3, 10, 19, 59, 0, DateTimeKind.Utc);
        Assert.Single(Value(h.As(MemberId).MyRsvps()));
        h.Now = new DateTime(2026, 3, 10, 20, 1, 0, DateTimeKind.Utc);
        Assert.Empty(Value(h.As(MemberId).MyRsvps()));
    }

    [Fact]
    public void Upcoming_ListsWhatHasntEnded_SoonestFirst()
    {
        var h = new ApiTestHarness();
        var later = h.Create(Event("Later", new DateTime(2026, 3, 20)));
        var sooner = h.Create(Event("Sooner", new DateTime(2026, 3, 5)));
        h.Create(Event("Past", new DateTime(2026, 2, 20)));

        var upcoming = Value(h.As(MemberId).GetUpcoming()).ToList();
        Assert.Equal(new[] { sooner.Id, later.Id }, upcoming.Select(o => o.Event.Id));
    }

    // ---- Categories and settings ----

    [Fact]
    public void OnlyAdministrators_ManageCategories_AndDeletingOneKeepsItsEvents()
    {
        var h = new ApiTestHarness();
        Assert.Equal(403, StatusOf(h.As(ModeratorId).AddCategory(new SaveCategoryRequest { Name = "Meetups", Colour = "#ff0000" })));
        Assert.Equal(403, StatusOf(h.As(MemberId).SaveSettings(new SaveSettingsRequest { WhoCanPost = PostingPolicy.Staff })));

        var category = Value(h.As(AdminId).AddCategory(new SaveCategoryRequest { Name = "Meetups", Colour = "#FF0000" }));
        Assert.Equal("#ff0000", category.Colour);

        var request = Event();
        request.CategoryId = category.Id;
        var created = h.Create(request);
        Assert.Equal("Meetups", created.CategoryName);
        Assert.Equal(1, Value(h.As(MemberId).GetInfo()).Categories.Single().EventCount);

        h.As(AdminId).DeleteCategory(category.Id);
        var after = Value(h.As(MemberId).GetEvent(created.Id)).Occurrence.Event;
        Assert.Null(after.CategoryId);
        Assert.Equal(string.Empty, after.CategoryName);
    }

    [Fact]
    public void Settings_RoundTrip_AndRefuseAnOddFirstDay()
    {
        var h = new ApiTestHarness();
        Assert.Equal(400, StatusOf(h.As(AdminId).SaveSettings(new SaveSettingsRequest { WhoCanPost = PostingPolicy.Members, FirstDayOfWeek = DayOfWeek.Wednesday })));
        h.As(AdminId).SaveSettings(new SaveSettingsRequest { GuestsCanView = true, WhoCanPost = PostingPolicy.Staff, FirstDayOfWeek = DayOfWeek.Sunday });

        var settings = Value(h.As(MemberId).GetInfo()).Settings;
        Assert.True(settings.GuestsCanView);
        Assert.Equal(PostingPolicy.Staff, settings.WhoCanPost);
        Assert.Equal(DayOfWeek.Sunday, settings.FirstDayOfWeek);
    }

    [Fact]
    public void StoredSettings_ParseFromNameValueRows()
    {
        var settings = CalendarMod.SettingsFrom(new[] { ("GuestsCanView", "1"), ("WhoCanPost", "1"), ("FirstDayOfWeek", "3"), ("Unknown", "x") });
        Assert.True(settings.GuestsCanView);
        Assert.Equal(PostingPolicy.Staff, settings.WhoCanPost);
        Assert.Equal(DayOfWeek.Monday, settings.FirstDayOfWeek); // Wednesday isn't allowed, so the default stays

        var rows = CalendarMod.RowsFrom(settings).ToList();
        Assert.Equal(settings.WhoCanPost, CalendarMod.SettingsFrom(rows).WhoCanPost);
    }
}
