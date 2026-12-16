using Vora.Api.Extensions;

namespace Vora.Api.Tests;

public class DatabaseStartupWaitTests
{
    private static readonly TimeSpan Short = TimeSpan.FromMilliseconds(5);

    [Fact]
    public async Task A_database_that_is_up_is_used_at_once_without_a_warning()
    {
        var calls = 0;
        var warnings = 0;

        var reached = await DatabaseStartupWait.UntilReachableAsync(
            _ => { calls++; return Task.FromResult(true); }, TimeSpan.FromSeconds(5), Short, () => warnings++, TestContext.Current.CancellationToken);

        reached.Should().BeTrue();
        calls.Should().Be(1);
        warnings.Should().Be(0);
    }

    [Fact]
    public async Task A_database_that_comes_up_later_is_waited_for_with_one_warning()
    {
        var calls = 0;
        var warnings = 0;

        var reached = await DatabaseStartupWait.UntilReachableAsync(
            _ => Task.FromResult(++calls == 3), TimeSpan.FromSeconds(5), Short, () => warnings++, TestContext.Current.CancellationToken);

        reached.Should().BeTrue();
        calls.Should().Be(3);
        warnings.Should().Be(1);
    }

    [Fact]
    public async Task A_failed_connection_attempt_counts_as_not_up_yet()
    {
        var calls = 0;

        var reached = await DatabaseStartupWait.UntilReachableAsync(
            _ => ++calls == 1 ? throw new InvalidOperationException("refused") : Task.FromResult(true),
            TimeSpan.FromSeconds(5), Short, () => { }, TestContext.Current.CancellationToken);

        reached.Should().BeTrue();
        calls.Should().Be(2);
    }

    [Fact]
    public async Task The_wait_gives_up_at_its_limit()
    {
        var limit = TimeSpan.FromMilliseconds(100);
        var started = DateTime.UtcNow;

        var reached = await DatabaseStartupWait.UntilReachableAsync(
            _ => Task.FromResult(false), limit, TimeSpan.FromMilliseconds(20), () => { }, TestContext.Current.CancellationToken);

        reached.Should().BeFalse();
        (DateTime.UtcNow - started).Should().BeLessThan(TimeSpan.FromSeconds(5));
    }
}
