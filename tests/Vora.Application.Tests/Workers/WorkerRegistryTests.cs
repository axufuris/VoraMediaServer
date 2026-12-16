using Microsoft.Extensions.Logging;
using Vora.Application.Settings;
using Vora.Application.Workers;
using Vora.Domain.Enums;
using Vora.Transcoding.Workers;

namespace Vora.Application.Tests.Workers;

public class WorkerRegistryTests
{
    private const string ServerVersionText = "1.4.0";
    private const string Node = "/dev/dri/renderD128";

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 2, 20, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class ListLogger : ILogger<WorkerRegistry>
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Add((logLevel, formatter(state, exception)));
    }

    private readonly Clock _clock = new();
    private readonly ListLogger _logger = new();
    private readonly WorkerRegistry _registry;
    private readonly List<string> _disconnected = [];

    public WorkerRegistryTests()
    {
        _registry = new WorkerRegistry(ServerVersionText, _clock, _logger);
    }

    private static WorkerRegistration Registration(
        string name = "node-a",
        string version = ServerVersionText,
        int protocol = WorkerProtocol.Version,
        int maxGpu = 2,
        int maxCpu = 1,
        IReadOnlyList<WorkerAccelerator>? accelerators = null) => new(
        name,
        version,
        protocol,
        [new WorkerGpu(Node, "AMD Radeon 780M", GpuVendor.Amd)],
        accelerators ?? [new WorkerAccelerator(HardwareAccelerationType.Vaapi, Node, GpuVendor.Amd, EncodesHdr: true, HasVulkanInterop: true)],
        maxGpu,
        maxCpu,
        ["/media => /mnt/media"]);

    private WorkerRegistrationResult Register(string connectionId, WorkerRegistration registration) =>
        _registry.Register(connectionId, registration, () => _disconnected.Add(connectionId));

    [Fact]
    public void A_worker_of_the_servers_version_and_protocol_is_accepted_listed_and_logged()
    {
        var result = Register("c1", Registration(name: "  node-a  "));

        result.Accepted.Should().BeTrue();
        result.Reason.Should().BeNull();
        var worker = _registry.List().Should().ContainSingle().Subject;
        worker.Id.Should().Be(result.WorkerId.GetValueOrDefault());
        worker.Name.Should().Be("node-a");
        worker.Version.Should().Be(ServerVersionText);
        worker.Gpus.Should().ContainSingle().Which.Vendor.Should().Be(GpuVendor.Amd);
        worker.Accelerators.Should().ContainSingle().Which.HasVulkanInterop.Should().BeTrue();
        worker.MaxGpuTranscodes.Should().Be(2);
        worker.MaxCpuTranscodes.Should().Be(1);
        worker.PathMappings.Should().Equal("/media => /mnt/media");
        worker.ConnectedAt.Should().Be(_clock.Now.UtcDateTime);
        worker.ConnectedAt.Kind.Should().Be(DateTimeKind.Utc);
        worker.LastHeartbeatAt.Should().Be(worker.ConnectedAt);
        _logger.Entries.Should().Equal((LogLevel.Information,
            "Transcode worker node-a (version 1.4.0) joined: VAAPI on /dev/dri/renderD128 (10-bit HEVC, Vulkan tone mapping); 2 GPU and 1 CPU transcode slots."));
    }

    [Fact]
    public void A_worker_with_no_gpu_that_passed_says_so_when_it_joins()
    {
        Register("c1", Registration(accelerators: []));

        _logger.Entries.Should().ContainSingle().Which.Message.Should().Contain("joined: no GPU passed its tests;");
    }

    [Theory]
    [InlineData("1.3.0", "The worker is version 1.3.0 and the server is version 1.4.0. Run the worker image of the server's version.")]
    [InlineData("1.4.0-beta.1", "The worker is version 1.4.0-beta.1 and the server is version 1.4.0. Run the worker image of the server's version.")]
    [InlineData("", "The worker is version unknown and the server is version 1.4.0. Run the worker image of the server's version.")]
    public void A_worker_of_another_version_is_refused_with_both_versions(string version, string reason)
    {
        var result = Register("c1", Registration(version: version));

        result.Should().Be(WorkerRegistrationResult.RefuseVersion(reason, ServerVersionText));
        _registry.List().Should().BeEmpty();
        _logger.Entries.Should().Equal((LogLevel.Warning, $"Refused transcode worker node-a: {reason}"));
    }

    [Fact]
    public void A_worker_of_another_protocol_is_refused_before_its_version_is_compared()
    {
        var result = Register("c1", Registration(version: "2.0.0", protocol: WorkerProtocol.Version + 1));

        result.Accepted.Should().BeFalse();
        result.Reason.Should().Be(
            $"The worker speaks protocol {WorkerProtocol.Version + 1} and the server protocol {WorkerProtocol.Version} "
            + "(worker version 2.0.0, server version 1.4.0). Run the worker image of the server's version.");
    }

    [Fact]
    public void A_worker_with_no_name_or_negative_slots_is_refused()
    {
        Register("c1", Registration(name: " ")).Reason.Should().Be("The worker sent no name.");
        Register("c2", Registration(maxGpu: -1)).Reason.Should().Be("The worker offered a negative number of transcode slots.");
        Register("c3", Registration(maxCpu: -1)).Accepted.Should().BeFalse();
        _registry.List().Should().BeEmpty();
    }

    [Fact]
    public void Registering_again_on_the_same_connection_keeps_the_worker_id()
    {
        var first = Register("c1", Registration());
        var second = Register("c1", Registration(maxGpu: 4));

        second.WorkerId.Should().Be(first.WorkerId);
        _registry.List().Should().ContainSingle().Which.MaxGpuTranscodes.Should().Be(4);
    }

    [Fact]
    public void A_heartbeat_moves_last_seen_and_records_the_running_jobs()
    {
        Register("c1", Registration());
        var joined = _clock.Now;
        _clock.Now = joined.AddSeconds(5);

        _registry.Heartbeat("c1", new WorkerHeartbeat(2)).Should().BeTrue();

        var worker = _registry.List().Single();
        worker.ConnectedAt.Should().Be(joined.UtcDateTime);
        worker.LastHeartbeatAt.Should().Be(_clock.Now.UtcDateTime);
        worker.RunningJobs.Should().Be(2);
    }

    [Fact]
    public void A_heartbeat_from_a_connection_that_never_registered_is_not_taken()
    {
        _registry.Heartbeat("nobody", new WorkerHeartbeat(0)).Should().BeFalse();
        _registry.List().Should().BeEmpty();
    }

    [Fact]
    public void Fifteen_seconds_without_a_heartbeat_drop_the_worker_and_close_its_connection()
    {
        Register("c1", Registration(name: "quiet"));
        Register("c2", Registration(name: "beating"));
        _clock.Now = _clock.Now.AddSeconds(10);
        _registry.Heartbeat("c2", new WorkerHeartbeat(0));

        _clock.Now = _clock.Now.AddSeconds(4.9);
        _registry.RemoveSilentWorkers().Should().BeEmpty();
        _disconnected.Should().BeEmpty();

        _clock.Now = _clock.Now.AddSeconds(0.1);
        var gone = _registry.RemoveSilentWorkers();

        gone.Should().ContainSingle().Which.Name.Should().Be("quiet");
        _disconnected.Should().Equal("c1");
        _registry.List().Select(worker => worker.Name).Should().Equal("beating");
        _logger.Entries.Last().Should().Be((LogLevel.Information, "Transcode worker quiet left: no heartbeat for 15 s, so the server closed its connection."));
    }

    [Fact]
    public void A_disconnect_removes_the_worker_once_and_says_why()
    {
        Register("c1", Registration(name: "clean"));
        Register("c2", Registration(name: "dropped"));

        _registry.Disconnected("c1", null);
        _registry.Disconnected("c2", new IOException("The network went away."));
        _registry.Disconnected("c1", null);
        _clock.Now = _clock.Now.AddMinutes(1);

        _registry.List().Should().BeEmpty();
        _registry.RemoveSilentWorkers().Should().BeEmpty();
        _disconnected.Should().BeEmpty();
        _logger.Entries.Skip(2).Should().Equal(
            (LogLevel.Information, "Transcode worker clean left: it disconnected."),
            (LogLevel.Information, "Transcode worker dropped left: its connection was lost (The network went away.)."));
    }

    [Fact]
    public void A_worker_dropped_for_silence_is_not_reported_again_when_its_connection_closes()
    {
        Register("c1", Registration());
        _clock.Now = _clock.Now.AddSeconds(20);
        _registry.RemoveSilentWorkers();
        var logged = _logger.Entries.Count;

        _registry.Disconnected("c1", null);

        _logger.Entries.Should().HaveCount(logged);
    }

    [Fact]
    public void Workers_are_listed_by_name()
    {
        Register("c1", Registration(name: "node-c"));
        Register("c2", Registration(name: "Node-b"));
        Register("c3", Registration(name: "node-a"));

        _registry.List().Select(worker => worker.Name).Should().Equal("node-a", "Node-b", "node-c");
    }

    [Fact]
    public void Workers_are_off_unless_enabled_with_a_join_token()
    {
        new WorkersOptions().AcceptsWorkers.Should().BeFalse();
        new WorkersOptions { Enabled = true }.AcceptsWorkers.Should().BeFalse();
        new WorkersOptions { Enabled = true, JoinToken = "  " }.AcceptsWorkers.Should().BeFalse();
        new WorkersOptions { JoinToken = "secret" }.AcceptsWorkers.Should().BeFalse();
        new WorkersOptions { Enabled = true, JoinToken = "secret" }.AcceptsWorkers.Should().BeTrue();
        new WorkersOptions().Dispatch.Should().BeFalse();
    }
}
