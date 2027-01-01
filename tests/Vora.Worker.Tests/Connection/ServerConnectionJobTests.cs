using System.Collections.Concurrent;
using Vora.Transcoding.Workers;
using Vora.Worker.Connection;
using Vora.Worker.Jobs;

namespace Vora.Worker.Tests.Connection;

public class ServerConnectionJobTests
{
    private static readonly Uri Server = new("http://vora:8080");

    private static readonly RunTimings Fast = new(
        Heartbeat: TimeSpan.FromMilliseconds(20),
        FirstRetry: TimeSpan.FromMilliseconds(10),
        MaxRetry: TimeSpan.FromMilliseconds(40),
        ConnectTimeout: TimeSpan.FromSeconds(5),
        StopTimeout: TimeSpan.FromSeconds(5));

    private static readonly WorkerRegistration Registration = new("node-a", "1.4.0", WorkerProtocol.Version, [], [], 0, 2, []);

    private readonly FakeServer _server = new();
    private readonly FakeJobs _jobs = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ServerConnection Connection() => new(Server, _server.Open, Fast, new ListLogger<ServerConnection>(), _jobs);

    private static async Task UntilAsync(Func<bool> condition, string what)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException($"Waited 10 s for {what}.");
            await Task.Delay(5, Ct);
        }
    }

    private sealed class FakeJobs : IJobHost
    {
        private readonly ConcurrentQueue<string> _calls = new();

        public FakeServer? Server { get; set; }

        public int RunningJobs { get; set; }

        public IReadOnlyList<string> Calls => _calls.ToList();

        public void Accept(StartJob job, IJobReports reports) => _calls.Enqueue("accept");

        public void Listen(StartListening job, IJobReports reports) => _calls.Enqueue("listen");

        public Task<bool> SetPausedAsync(Guid jobId, bool paused) => Task.FromResult(true);

        public void Stop(Guid jobId) => _calls.Enqueue("stop");

        public Task HandBackAllAsync()
        {
            _calls.Enqueue(Server?.Links.Single().Stopped == true ? "hand back after disconnecting" : "hand back while connected");
            return Task.CompletedTask;
        }

        public Task AbandonAllAsync()
        {
            _calls.Enqueue("abandon");
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task The_link_serves_the_job_host_and_heartbeats_carry_its_running_jobs()
    {
        _jobs.RunningJobs = 2;
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(Ct);

        var run = Connection().RunAsync(Registration, stopping.Token);
        await UntilAsync(() => _server.Links.SingleOrDefault()?.Heartbeats >= 2, "two heartbeats");
        await stopping.CancelAsync();
        await run;

        var link = _server.Links.Single();
        link.Jobs.Should().BeSameAs(_jobs);
        link.LastHeartbeat.Should().Be(new WorkerHeartbeat(2));
    }

    [Fact]
    public async Task Stopping_hands_the_running_jobs_back_before_it_disconnects()
    {
        _jobs.Server = _server;
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(Ct);

        var run = Connection().RunAsync(Registration, stopping.Token);
        await UntilAsync(() => _server.Links.SingleOrDefault()?.Heartbeats >= 1, "a heartbeat");
        await stopping.CancelAsync();

        (await run).Should().Be(WorkerProgram.Succeeded);
        _jobs.Calls.Should().Equal("hand back while connected");
        _server.Links.Single().Stopped.Should().BeTrue();
    }

    [Fact]
    public async Task A_lost_connection_stops_its_jobs_before_connecting_again()
    {
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(Ct);

        var run = Connection().RunAsync(Registration, stopping.Token);
        await UntilAsync(() => _server.Links.SingleOrDefault()?.Heartbeats >= 1, "a heartbeat");
        _server.Links.Single().Drop(new InvalidOperationException("gone"));
        await UntilAsync(() => _server.Links.Count == 2 && _server.Links[1].Heartbeats >= 1, "the second connection");
        await stopping.CancelAsync();
        await run;

        _jobs.Calls.Should().Equal("abandon", "hand back while connected");
        _server.Links[1].Jobs.Should().BeSameAs(_jobs);
    }
}
