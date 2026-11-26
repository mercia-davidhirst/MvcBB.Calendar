using MvcBB.Calendar.Api;
using MvcBB.Shared.Models.User;
using static MvcBB.Calendar.Tests.ApiTestHarness;

namespace MvcBB.Calendar.Tests;

public class BirthdayTests
{
    private static List<MemberBirthday> Birthdays(ApiTestHarness h, int? userId, DateTime from, DateTime to) =>
        Value(h.As(userId).GetBirthdays(from, to)).ToList();

    private static void SetBirthday(ApiTestHarness h, int userId, int day, int month, int? year = null)
    {
        var user = h.CoreStore.Users.Single(u => u.Id == userId);
        user.BirthDay = day;
        user.BirthMonth = month;
        user.BirthYear = year;
    }

    [Fact]
    public void Birthdays_ShowEachYear_WithTheAgeOnlyWhenAYearWasGiven()
    {
        var h = new ApiTestHarness();
        SetBirthday(h, MemberId, 14, 3, 1990);
        SetBirthday(h, AuthorId, 20, 3);

        var march = Birthdays(h, MemberId, new DateTime(2026, 3, 1), new DateTime(2026, 4, 1));
        Assert.Equal(new[] { "Attendee", "Organiser" }, march.Select(b => b.Username));
        Assert.Equal(new DateTime(2026, 3, 14), march[0].Date);
        Assert.Equal(36, march[0].AgeTurning);
        Assert.Null(march[1].AgeTurning);

        Assert.Single(Birthdays(h, MemberId, new DateTime(2027, 3, 1), new DateTime(2027, 4, 1)), b => b.AgeTurning == 37);
        Assert.Empty(Birthdays(h, MemberId, new DateTime(2026, 4, 1), new DateTime(2026, 5, 1)));
    }

    [Fact]
    public void LeapDayBirthdays_FallOnThe28th_AndRangesAcrossTheYearEndWork()
    {
        var h = new ApiTestHarness();
        SetBirthday(h, MemberId, 29, 2);
        SetBirthday(h, AuthorId, 1, 1, 2000);

        Assert.Equal(new DateTime(2027, 2, 28), Birthdays(h, MemberId, new DateTime(2027, 2, 1), new DateTime(2027, 3, 1)).Single().Date);
        Assert.Equal(new DateTime(2028, 2, 29), Birthdays(h, MemberId, new DateTime(2028, 2, 1), new DateTime(2028, 3, 1)).Single().Date);

        var newYear = Birthdays(h, MemberId, new DateTime(2026, 12, 28), new DateTime(2027, 1, 5)).Single();
        Assert.Equal(new DateTime(2027, 1, 1), newYear.Date);
        Assert.Equal(27, newYear.AgeTurning);
    }

    [Fact]
    public void Birthdays_HideAnonymizedMembers_FollowGuestAccess_AndCanBeTurnedOff()
    {
        var h = new ApiTestHarness();
        SetBirthday(h, MemberId, 14, 3);
        SetBirthday(h, AuthorId, 15, 3);
        h.CoreStore.Users.Single(u => u.Id == AuthorId).Role = UserRole.Deleted;

        Assert.Single(Birthdays(h, MemberId, new DateTime(2026, 3, 1), new DateTime(2026, 4, 1)));
        Assert.Equal(401, StatusOf(h.As(null).GetBirthdays(new DateTime(2026, 3, 1), new DateTime(2026, 4, 1))));
        Assert.Equal(400, StatusOf(h.As(MemberId).GetBirthdays(new DateTime(2026, 1, 1), new DateTime(2026, 6, 1))));

        h.As(AdminId).SaveSettings(new SaveSettingsRequest { WhoCanPost = PostingPolicy.Members, ShowBirthdays = false });
        Assert.Empty(Birthdays(h, MemberId, new DateTime(2026, 3, 1), new DateTime(2026, 4, 1)));
        Assert.False(Value(h.As(MemberId).GetInfo()).Settings.ShowBirthdays);
    }
}
