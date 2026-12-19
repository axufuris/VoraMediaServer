using Vora.Application.Iptv;

namespace Vora.Application.Tests.Iptv;

public class DvrStreamRunsTests
{
    private static readonly TimeSpan OneSecond = TimeSpan.FromSeconds(1);

    [Fact]
    public void A_stream_that_ends_within_seconds_five_times_in_a_row_keeps_ending()
    {
        var runs = new DvrStreamRuns();

        for (var i = 0; i < DvrStreamRuns.ShortRunsInARowLimit - 1; i++) runs.Ended(OneSecond);
        runs.KeepsEnding.Should().BeFalse("a few drops are reconnected");

        runs.Ended(OneSecond);

        runs.KeepsEnding.Should().BeTrue();
        runs.HoldsOnlyARepeatedClip.Should().BeTrue("no run ever got past the first seconds, so the file is the same clip over and over");
    }

    [Fact]
    public void A_run_that_lasts_starts_the_count_again()
    {
        var runs = new DvrStreamRuns();
        for (var i = 0; i < DvrStreamRuns.ShortRunsInARowLimit - 1; i++) runs.Ended(OneSecond);

        runs.Ended(TimeSpan.FromMinutes(20));
        for (var i = 0; i < DvrStreamRuns.ShortRunsInARowLimit - 1; i++) runs.Ended(OneSecond);

        runs.KeepsEnding.Should().BeFalse();
    }

    [Fact]
    public void A_stream_that_recorded_properly_before_it_kept_ending_keeps_what_it_recorded()
    {
        var runs = new DvrStreamRuns();
        runs.Ended(TimeSpan.FromMinutes(40));

        for (var i = 0; i < DvrStreamRuns.ShortRunsInARowLimit; i++) runs.Ended(OneSecond);

        runs.KeepsEnding.Should().BeTrue();
        runs.HoldsOnlyARepeatedClip.Should().BeFalse();
    }

    [Fact]
    public void A_run_of_exactly_the_short_limit_counts_as_lasting()
    {
        var runs = new DvrStreamRuns();

        for (var i = 0; i < DvrStreamRuns.ShortRunsInARowLimit; i++) runs.Ended(DvrStreamRuns.ShortRun);

        runs.KeepsEnding.Should().BeFalse();
        runs.EverRanLong.Should().BeTrue();
    }
}
