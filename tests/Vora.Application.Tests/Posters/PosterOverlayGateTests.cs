using Vora.Application.Posters;

namespace Vora.Application.Tests.Posters;

public sealed class PosterOverlayGateTests
{
    private readonly PosterOverlayGate _gate = new(TimeProvider.System);
    private readonly Guid _library = Guid.NewGuid();

    [Fact]
    public async Task A_pass_waiting_for_the_library_gets_it_when_the_holder_ends_and_a_task_that_stepped_aside_is_queued_again()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var requeued = 0;
        var holder = await _gate.EnterAsync(_library, cancellationToken);

        _gate.EnterOrRunWhenFree(_library, () => requeued++, cancellationToken).Should().BeNull();
        var waiting = _gate.EnterAsync(_library, cancellationToken);
        waiting.IsCompleted.Should().BeFalse();

        holder.Dispose();

        requeued.Should().Be(1);
        var next = await waiting.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
        _gate.EnterOrRunWhenFree(_library, () => requeued++, cancellationToken).Should().BeNull();

        next.Dispose();

        requeued.Should().Be(2);
        using var free = _gate.EnterOrRunWhenFree(_library, () => requeued++, cancellationToken);
        free.Should().NotBeNull();
    }

    [Fact]
    public async Task Each_task_that_stepped_aside_is_queued_again_once()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var requeued = new List<string>();
        var holder = await _gate.EnterAsync(_library, cancellationToken);
        _gate.EnterOrRunWhenFree(_library, () => requeued.Add("pass"), cancellationToken);
        _gate.EnterOrRunWhenFree(_library, () => requeued.Add("redraw"), cancellationToken);

        holder.Dispose();
        holder.Dispose();
        _gate.EnterOrRunWhenFree(_library, () => requeued.Add("late"), cancellationToken)?.Dispose();

        requeued.Should().Equal("pass", "redraw");
    }

    [Fact]
    public async Task Another_library_is_never_held_up()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var holder = await _gate.EnterAsync(_library, cancellationToken);

        using var other = _gate.EnterOrRunWhenFree(Guid.NewGuid(), () => { }, cancellationToken);

        other.Should().NotBeNull();
    }

    [Fact]
    public async Task A_holder_cancelled_by_the_admin_leaves_the_tasks_that_stepped_aside_to_the_next_pass()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var cancelled = new CancellationTokenSource();
        var requeued = 0;
        var holder = await _gate.EnterAsync(_library, cancelled.Token);
        _gate.EnterOrRunWhenFree(_library, () => requeued++, cancellationToken).Should().BeNull();

        cancelled.Cancel();
        holder.Dispose();

        requeued.Should().Be(0);
        var next = _gate.EnterOrRunWhenFree(_library, () => requeued++, cancellationToken);
        next.Should().NotBeNull();
        next?.Dispose();
        requeued.Should().Be(0);
    }

    [Fact]
    public async Task A_task_that_stepped_aside_from_a_cancelled_holder_is_not_fired_by_a_later_one()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var cancelled = new CancellationTokenSource();
        var requeued = new List<string>();
        var first = await _gate.EnterAsync(_library, cancelled.Token);
        _gate.EnterOrRunWhenFree(_library, () => requeued.Add("dropped"), cancellationToken);
        cancelled.Cancel();
        first.Dispose();

        var second = await _gate.EnterAsync(_library, cancellationToken);
        _gate.EnterOrRunWhenFree(_library, () => requeued.Add("kept"), cancellationToken);
        second.Dispose();

        requeued.Should().Equal("kept");
    }

    [Fact]
    public void A_library_waits_for_one_later_pass_at_a_time()
    {
        var clock = new Timers();
        var gate = new PosterOverlayGate(clock);
        var runs = 0;

        gate.RunLater(_library, TimeSpan.FromMinutes(61), () => runs++).Should().BeTrue();
        gate.RunLater(_library, TimeSpan.FromMinutes(61), () => runs++).Should().BeFalse();
        gate.RunLater(Guid.NewGuid(), TimeSpan.FromMinutes(61), () => runs++).Should().BeTrue();

        clock.Created[0].Fire();

        runs.Should().Be(1);
        gate.RunLater(_library, TimeSpan.FromMinutes(61), () => runs++).Should().BeTrue();
        clock.Created.Select(timer => timer.DueTime).Should().AllBeEquivalentTo(TimeSpan.FromMinutes(61));
    }

    private sealed class Timers : TimeProvider
    {
        public List<Timer> Created { get; } = [];

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new Timer(() => callback(state), dueTime);
            Created.Add(timer);
            return timer;
        }

        public sealed class Timer(Action fire, TimeSpan dueTime) : ITimer
        {
            public TimeSpan DueTime { get; } = dueTime;
            public void Fire() => fire();
            public bool Change(TimeSpan dueTime, TimeSpan period) => true;
            public void Dispose() { }
            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }
}
