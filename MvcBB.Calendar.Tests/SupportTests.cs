using MvcBB.Calendar.App;
using Api = MvcBB.Calendar.Api;

namespace MvcBB.Calendar.Tests;

/// <summary>The App's helpers and the API's pure rules, on their own.</summary>
public class SupportTests
{
    private static EventOccurrenceDto Occurrence(DateTime start, DateTime? end, bool allDay = false, string title = "Watch-along") => new()
    {
        Event = new CalendarEventDto { Id = 7, Title = title, IsAllDay = allDay, LocalStartsAt = start, LocalEndsAt = end },
        Date = start.Date,
        LocalStartsAt = start,
        LocalEndsAt = end,
        StartsAt = DateTime.SpecifyKind(start, DateTimeKind.Utc),
        EndsAt = end.HasValue ? DateTime.SpecifyKind(end.Value, DateTimeKind.Utc) : null
    };

    [Fact]
    public void Days_CoverEveryDayTouched_ButNotAMidnightEnd()
    {
        var overnight = Occurrence(new DateTime(2026, 3, 13, 22, 0, 0), new DateTime(2026, 3, 14, 1, 0, 0));
        Assert.Equal(new[] { new DateTime(2026, 3, 13), new DateTime(2026, 3, 14) }, overnight.Days());

        var allDay = Occurrence(new DateTime(2026, 3, 20), new DateTime(2026, 3, 21), allDay: true);
        Assert.Equal(new[] { new DateTime(2026, 3, 20) }, allDay.Days());

        var noEnd = Occurrence(new DateTime(2026, 3, 20, 9, 0, 0), null);
        Assert.Equal(new[] { new DateTime(2026, 3, 20) }, noEnd.Days());
    }

    [Fact]
    public void When_DescribesTheTimes()
    {
        var formats = new SiteFormats("dd/MM/yyyy", "HH:mm");
        Assert.Equal("20:00 - 22:30", CalendarDisplay.When(Occurrence(new DateTime(2026, 3, 10, 20, 0, 0), new DateTime(2026, 3, 10, 22, 30, 0)), formats));
        Assert.Equal("All day", CalendarDisplay.When(Occurrence(new DateTime(2026, 3, 10), null, allDay: true), formats));
        Assert.Equal("Fri 20 Mar - Sun 22 Mar", CalendarDisplay.When(Occurrence(new DateTime(2026, 3, 20), new DateTime(2026, 3, 23), allDay: true), formats));
        Assert.Equal("8:00 PM", CalendarDisplay.Time(new DateTime(2026, 3, 10, 20, 0, 0), new SiteFormats("dd/MM/yyyy", "h:mm tt")));
    }

    [Fact]
    public void Colour_OnlyLetsThroughHexColours()
    {
        Assert.Equal("#a1b2c3", CalendarDisplay.Colour("#a1b2c3"));
        Assert.Equal("#6c757d", CalendarDisplay.Colour("red; background: url(x)"));
        Assert.Equal("#6c757d", CalendarDisplay.Colour(null));
        Assert.Equal("#000", CalendarDisplay.TextOn("#ffff00"));
        Assert.Equal("#fff", CalendarDisplay.TextOn("#000080"));
    }

    [Fact]
    public void EventForm_RoundTripsAnEvent()
    {
        var timed = new CalendarEventDto
        {
            Id = 3,
            Title = "Late show",
            LocalStartsAt = new DateTime(2026, 3, 13, 22, 0, 0),
            LocalEndsAt = new DateTime(2026, 3, 14, 1, 0, 0),
            Recurrence = RecurrenceFrequency.Weekly,
            RecurrenceInterval = 2,
            AllowRsvp = true
        };
        var form = EventFormModel.From(timed);
        Assert.Equal(new DateTime(2026, 3, 13), form.StartDate);
        Assert.Equal(new TimeSpan(22, 0, 0), form.StartTime);
        Assert.Equal(new DateTime(2026, 3, 14), form.EndDate);
        Assert.Equal(new TimeSpan(1, 0, 0), form.EndTime);
        Assert.Equal(2, form.RecurrenceInterval);

        var allDay = new CalendarEventDto { IsAllDay = true, LocalStartsAt = new DateTime(2026, 3, 20), LocalEndsAt = new DateTime(2026, 3, 23) };
        var allDayForm = EventFormModel.From(allDay);
        Assert.Null(allDayForm.StartTime);
        Assert.Equal(new DateTime(2026, 3, 22), allDayForm.EndDate);

        var oneDay = EventFormModel.From(new CalendarEventDto { IsAllDay = true, LocalStartsAt = new DateTime(2026, 3, 20) });
        Assert.Null(oneDay.EndDate);
    }

    [Fact]
    public void Ics_EscapesText_FoldsLongLines_AndUsesUtc()
    {
        var o = Occurrence(new DateTime(2026, 3, 10, 20, 0, 0), new DateTime(2026, 3, 10, 22, 0, 0),
            title: "Watch-along; episodes 1, 2 and " + new string('x', 100));
        o.Event.Location = "Online";
        var ics = IcsWriter.Write(o, "https://example.test/Calendar/Event/7?date=2026-03-10", "example.test", new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc));

        Assert.Contains("DTSTART:20260310T200000Z", ics);
        Assert.Contains("DTEND:20260310T220000Z", ics);
        Assert.Contains("SUMMARY:Watch-along\\; episodes 1\\, 2 and", ics);
        Assert.All(ics.Split("\r\n"), line => Assert.True(System.Text.Encoding.UTF8.GetByteCount(line) <= 75));
        var fileName = IcsWriter.FileName(o);
        Assert.StartsWith("Watch-along-episodes-1-2-and-xxx", fileName);
        Assert.EndsWith("x-2026-03-10.ics", fileName);
        Assert.Equal(60 + "-2026-03-10.ics".Length, fileName.Length);

        var allDay = IcsWriter.Write(Occurrence(new DateTime(2026, 3, 20), null, allDay: true), "u", "h", DateTime.UtcNow);
        Assert.Contains("DTSTART;VALUE=DATE:20260320", allDay);
        Assert.Contains("DTEND;VALUE=DATE:20260321", allDay);
    }

    [Fact]
    public void ParseDate_AcceptsOnlyIsoDatesInRange()
    {
        Assert.Equal(new DateTime(2026, 3, 10), CalendarController.ParseDate("2026-03-10"));
        Assert.Null(CalendarController.ParseDate("10/03/2026"));
        Assert.Null(CalendarController.ParseDate("1900-01-01"));
        Assert.Null(CalendarController.ParseDate(null));
    }

    [Fact]
    public void RateLimiter_CapsEventsPerWindow()
    {
        var now = new DateTime(2026, 3, 1);
        var limiter = new CalendarRateLimiter(() => now);
        for (var i = 0; i < CalendarRateLimiter.MaxEvents; i++) Assert.True(limiter.TryAcquire(1));
        Assert.False(limiter.TryAcquire(1));
        Assert.True(limiter.TryAcquire(2));
        now = now.Add(CalendarRateLimiter.Window);
        Assert.True(limiter.TryAcquire(1));
    }

    [Fact]
    public void RecurrenceRules_FindOccurrencesFarFromTheStart()
    {
        var daily = new Api.CalendarEvent
        {
            LocalStartsAt = new DateTime(2020, 1, 1, 9, 0, 0),
            Recurrence = Api.RecurrenceFrequency.Daily,
            RecurrenceInterval = 3
        };
        var starts = Api.RecurrenceRules.StartsBetween(daily, new DateTime(2026, 3, 1), new DateTime(2026, 3, 8)).ToList();
        Assert.NotEmpty(starts);
        Assert.All(starts, s => Assert.Equal(0, (s.Date - new DateTime(2020, 1, 1)).Days % 3));
        Assert.Equal(starts[0], Api.RecurrenceRules.StartOn(daily, starts[0].Date));
        Assert.Null(Api.RecurrenceRules.StartOn(daily, starts[0].Date.AddDays(1)));

        var leapDay = new Api.CalendarEvent { LocalStartsAt = new DateTime(2024, 2, 29, 12, 0, 0), Recurrence = Api.RecurrenceFrequency.Yearly };
        Assert.Equal(new DateTime(2025, 2, 28, 12, 0, 0), Api.RecurrenceRules.StartOn(leapDay, new DateTime(2025, 2, 28)));
    }
}
