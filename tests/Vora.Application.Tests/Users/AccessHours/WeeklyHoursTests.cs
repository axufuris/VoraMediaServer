using Vora.Application.Users.AccessHours;

namespace Vora.Application.Tests.Users.AccessHours;

public class WeeklyHoursTests
{
    // 2027-01-04 is a Monday.
    private static DateTime On(DayOfWeek day, string time) =>
        new DateTime(2027, 1, 3).AddDays((int)day) + TimeSpan.Parse(time, System.Globalization.CultureInfo.InvariantCulture);

    private static WeeklyHours Hours(params (DayOfWeek Day, string Start, string End)[] windows) =>
        new(windows.Select(w => new HoursWindow(w.Day, TimeSpan.Parse(w.Start, System.Globalization.CultureInfo.InvariantCulture), TimeSpan.Parse(w.End, System.Globalization.CultureInfo.InvariantCulture))).ToList());

    [Theory]
    [InlineData("07:59", false)]
    [InlineData("08:00", true)]
    [InlineData("19:59", true)]
    [InlineData("20:00", false)]
    public void A_window_holds_from_its_start_to_just_before_its_end(string time, bool open) =>
        Hours((DayOfWeek.Monday, "08:00", "20:00")).IsOpen(On(DayOfWeek.Monday, time)).Should().Be(open);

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
