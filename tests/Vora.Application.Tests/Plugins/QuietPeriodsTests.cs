using Vora.Plugins.Providers.Local;

namespace Vora.Application.Tests.Plugins;

public class QuietPeriodsTests
{
    private sealed class ManualClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 19, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Fact]
    public void A_path_is_handed_over_once_it_has_been_quiet_for_the_whole_period()
    {
        var clock = new ManualClock();
        using var quiet = new QuietPeriods(TimeSpan.FromSeconds(30), _ => Task.CompletedTask, clock);

        quiet.Touch("/movies/Heat.mkv");
        clock.Now = clock.Now.AddSeconds(20);
        quiet.Touch("/movies/Heat.mkv");
        clock.Now = clock.Now.AddSeconds(20);
        quiet.TakeQuiet().Should().BeEmpty();

        clock.Now = clock.Now.AddSeconds(10);
        quiet.TakeQuiet().Should().Equal("/movies/Heat.mkv");
        quiet.TakeQuiet().Should().BeEmpty();
    }
}
