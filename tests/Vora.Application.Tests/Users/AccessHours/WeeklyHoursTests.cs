using Vora.Application.Users.AccessHours;

namespace Vora.Application.Tests.Users.AccessHours;

public class WeeklyHoursTests
{
    // 2027-01-04 is a Monday.
    private static DateTime On(DayOfWeek day, string time) =>
        new DateTime(2027, 1, 3).AddDays((int)day) + TimeSpan.Parse(time, System.Globalization.CultureInfo.InvariantCulture);

    private static WeeklyHours Hours(params (DayOfWeek Day, string Start, string End)[] windows) =>
        new(windows.Select(w => new HoursWindow(w.Day, TimeSpan.Parse(w.Start, System.Globalization.CultureInfo.InvariantCulture), TimeSpan.Parse(w.End, System.Globalization.CultureInfo.InvariantCulture), TimeZoneInfo.Utc)).ToList());

    [Theory]
    [InlineData("07:59", false)]
    [InlineData("08:00", true)]
    [InlineData("19:59", true)]
    [InlineData("20:00", false)]
    public void A_window_holds_from_its_start_to_just_before_its_end(string time, bool open) =>
        Hours((DayOfWeek.Monday, "08:00", "20:00")).IsOpen(On(DayOfWeek.Monday, time)).Should().Be(open);

    [Fact]
    public void The_open_times_of_the_coming_days_start_with_the_one_that_runs_now_and_stop_at_the_last_day()
    {
        var hours = Hours((DayOfWeek.Monday, "08:00", "20:00"), (DayOfWeek.Wednesday, "10:00", "12:00"));
        var now = On(DayOfWeek.Monday, "11:00");

        hours.OpenTimes(now, 21).Should().HaveCount(7)
            .And.StartWith([new OpenTime(On(DayOfWeek.Monday, "08:00"), On(DayOfWeek.Monday, "20:00")), new OpenTime(On(DayOfWeek.Wednesday, "10:00"), On(DayOfWeek.Wednesday, "12:00"))])
            .And.EndWith(new OpenTime(On(DayOfWeek.Monday, "08:00").AddDays(21), now.AddDays(21)));
    }

    [Fact]
    public void A_day_without_a_window_is_closed() =>
        Hours((DayOfWeek.Monday, "08:00", "20:00")).IsOpen(On(DayOfWeek.Tuesday, "12:00")).Should().BeFalse();

    [Theory]
    [InlineData(DayOfWeek.Friday, "19:59", false)]
    [InlineData(DayOfWeek.Friday, "20:00", true)]
    [InlineData(DayOfWeek.Saturday, "00:30", true)]
    [InlineData(DayOfWeek.Saturday, "01:59", true)]
    [InlineData(DayOfWeek.Saturday, "02:00", false)]
    [InlineData(DayOfWeek.Friday, "01:00", false)]
    public void An_end_before_the_start_runs_past_midnight(DayOfWeek day, string time, bool open) =>
        Hours((DayOfWeek.Friday, "20:00", "02:00")).IsOpen(On(day, time)).Should().Be(open);

    [Fact]
    public void Past_midnight_on_Saturday_reaches_into_the_next_week() =>
        Hours((DayOfWeek.Saturday, "22:00", "01:00")).IsOpen(On(DayOfWeek.Sunday, "00:30")).Should().BeTrue();

    [Theory]
    [InlineData("00:00", "23:59")]
    [InlineData("00:00", "00:00")]
    public void A_whole_day_has_no_closed_minute(string start, string end) =>
        Hours((DayOfWeek.Monday, start, end)).IsOpen(On(DayOfWeek.Monday, "23:59").AddSeconds(30)).Should().BeTrue();

    [Fact]
    public void Every_day_all_day_never_closes()
    {
        var hours = Hours(Enum.GetValues<DayOfWeek>().Select(day => (day, "00:00", "23:59")).ToArray());

        hours.IsOpen(On(DayOfWeek.Wednesday, "23:59")).Should().BeTrue();
        hours.ClosesAt(On(DayOfWeek.Wednesday, "12:00")).Should().BeNull();
    }

    [Fact]
    public void Windows_that_touch_are_one_opening()
    {
        var hours = Hours((DayOfWeek.Monday, "08:00", "12:00"), (DayOfWeek.Monday, "12:00", "15:00"), (DayOfWeek.Monday, "14:00", "20:00"));

        hours.ClosesAt(On(DayOfWeek.Monday, "09:00")).Should().Be(On(DayOfWeek.Monday, "20:00"));
    }

    [Theory]
    [InlineData("2027-03-08T14:00:00Z", "2027-03-15T13:00:00Z")]
    [InlineData("2027-11-01T13:00:00Z", "2027-11-08T14:00:00Z")]
    public void Eight_in_the_morning_stays_eight_when_the_clocks_change(string thisMonday, string nextMonday)
    {
        var chicago = TimeZoneInfo.FindSystemTimeZoneById("America/Chicago");
        var hours = new WeeklyHours([new HoursWindow(DayOfWeek.Monday, TimeSpan.FromHours(8), TimeSpan.FromHours(20), chicago)]);
        var opens = DateTimeOffset.Parse(thisMonday, System.Globalization.CultureInfo.InvariantCulture).UtcDateTime;

        hours.IsOpen(opens).Should().BeTrue();
        hours.IsOpen(opens.AddSeconds(-1)).Should().BeFalse();
        hours.OpensAt(opens).Should().Be(DateTimeOffset.Parse(nextMonday, System.Globalization.CultureInfo.InvariantCulture).UtcDateTime);
    }

    [Fact]
    public void Always_open_stays_so_in_the_week_the_clocks_change()
    {
        var chicago = TimeZoneInfo.FindSystemTimeZoneById("America/Chicago");
        var hours = new WeeklyHours(Enum.GetValues<DayOfWeek>().Select(day => new HoursWindow(day, TimeSpan.Zero, new TimeSpan(23, 59, 0), chicago)).ToList());

        for (var at = new DateTime(2027, 3, 1, 0, 30, 0, DateTimeKind.Utc); at.Month < 4; at = at.AddHours(1))
        {
            hours.IsOpen(at).Should().BeTrue();
            hours.ClosesAt(at).Should().BeNull();
        }
    }

    [Fact]
    public void Blocks_set_in_two_time_zones_each_keep_their_own()
    {
        var hours = new WeeklyHours([
            new HoursWindow(DayOfWeek.Monday, TimeSpan.FromHours(8), TimeSpan.FromHours(9), TimeZoneInfo.FindSystemTimeZoneById("America/New_York")),
            new HoursWindow(DayOfWeek.Monday, TimeSpan.FromHours(8), TimeSpan.FromHours(9), TimeZoneInfo.FindSystemTimeZoneById("America/Chicago"))
        ]);

        hours.ClosesAt(On(DayOfWeek.Monday, "13:30")).Should().Be(On(DayOfWeek.Monday, "15:00"));
    }

    [Fact]
    public void It_says_when_it_opens_next()
    {
        var hours = Hours((DayOfWeek.Monday, "08:00", "12:00"), (DayOfWeek.Monday, "16:00", "20:00"));

        hours.OpensAt(On(DayOfWeek.Monday, "13:00")).Should().Be(On(DayOfWeek.Monday, "16:00"));
        hours.OpensAt(On(DayOfWeek.Monday, "21:00")).Should().Be(On(DayOfWeek.Monday, "08:00").AddDays(7));
    }

    [Fact]
    public void The_message_names_the_day_and_time()
    {
        var now = On(DayOfWeek.Monday, "21:00");

        HoursMessage.For("Kids", On(DayOfWeek.Monday, "22:00"), now).Should().Be("Kids can use Vora again today at 10:00 PM.");
        HoursMessage.For("Kids", On(DayOfWeek.Tuesday, "08:00"), now).Should().Be("Kids can use Vora again tomorrow at 8:00 AM.");
        HoursMessage.For("Kids", On(DayOfWeek.Saturday, "08:30"), now).Should().Be("Kids can use Vora again on Saturday at 8:30 AM.");
        HoursMessage.For("Kids", On(DayOfWeek.Monday, "08:00").AddDays(7), now).Should().Be("Kids can use Vora again next Monday at 8:00 AM.");
        HoursMessage.For("Kids", null, now).Should().Be("Kids can't use Vora right now.");
    }
}
