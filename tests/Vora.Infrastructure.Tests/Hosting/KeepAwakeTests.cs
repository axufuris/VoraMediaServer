using Microsoft.Extensions.Logging.Abstractions;
using Vora.Transcoding.Hosting;

namespace Vora.Infrastructure.Tests.Hosting;

public class KeepAwakeTests
{
    private sealed class FakeBlocker : ISleepBlocker
    {
        public bool Holding { get; private set; }

        public int Changes { get; private set; }

        public void Hold(bool busy)
        {
            if (busy != Holding)
            {
                Holding = busy;
                Changes++;
            }
        }

        public void Dispose()
        {
        }
    }

    private static Task CheckAsync(FakeBlocker blocker, Func<CancellationToken, Task<bool>> busy) =>
        KeepAwake.CheckAsync(blocker, busy, NullLogger.Instance, TestContext.Current.CancellationToken);

    [Fact]
    public async Task Sleep_is_held_while_busy_and_let_go_after()
    {
        var blocker = new FakeBlocker();

        await CheckAsync(blocker, _ => Task.FromResult(true));
        blocker.Holding.Should().BeTrue();

        await CheckAsync(blocker, _ => Task.FromResult(true));
        await CheckAsync(blocker, _ => Task.FromResult(false));

        blocker.Holding.Should().BeFalse();
        blocker.Changes.Should().Be(2);
    }

    [Fact]
    public async Task A_failed_check_keeps_what_was_held()
    {
        var blocker = new FakeBlocker();
        await CheckAsync(blocker, _ => Task.FromResult(true));

        await CheckAsync(blocker, _ => throw new InvalidOperationException("database down"));

        blocker.Holding.Should().BeTrue();
    }

    [Fact]
    public async Task Stopping_lets_go_of_sleep()
    {
        var blocker = new FakeBlocker();
        using var stop = new CancellationTokenSource();

        var run = KeepAwake.RunAsync(blocker, _ => Task.FromResult(true), TimeSpan.FromMilliseconds(10), NullLogger.Instance, stop.Token);
        await Task.Delay(50, TestContext.Current.CancellationToken);
        blocker.Holding.Should().BeTrue();
        await stop.CancelAsync();
        await run;

        blocker.Holding.Should().BeFalse();
    }
}
