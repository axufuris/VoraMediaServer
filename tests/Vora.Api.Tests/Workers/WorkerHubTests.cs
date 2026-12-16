extern alias worker;

using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Api.Hubs;
using Vora.Api.Tests.Infra;
using Vora.Application.Settings;
using Vora.Application.Workers;
using Vora.Application.Workers.ViewModels;
using Vora.Domain.Enums;
using Vora.Infrastructure.Workers;
using Vora.Transcoding.Workers;
using worker::Vora.Worker.Connection;
using static Vora.Api.Tests.Workers.WorkerTestKit;

namespace Vora.Api.Tests.Workers;

public sealed class WorkerHubTests(VoraApiTestFactory factory) : IClassFixture<VoraApiTestFactory>
{
    private readonly ManualClock _clock = new();
    private readonly CapturedLogs _logs = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly RunTimings FastTimings = new(
        Heartbeat: TimeSpan.FromMilliseconds(100),
        FirstRetry: TimeSpan.FromMilliseconds(50),
        MaxRetry: TimeSpan.FromMilliseconds(200),
        ConnectTimeout: TimeSpan.FromSeconds(10),
        StopTimeout: TimeSpan.FromSeconds(5));

    private Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> Host() => factory.WithWorkers(JoinToken, _clock, _logs);

    [Fact]
    public async Task A_worker_with_the_join_token_registers_and_admins_see_it_without_its_token_or_connection()
    {
        await using var host = Host();
        using var admin = Admin(host);
        await using var link = Link(host, JoinToken);

        await link.StartAsync(Ct);
        var result = await link.RegisterAsync(Registration(), Ct);

        result.Accepted.Should().BeTrue();
        result.Reason.Should().BeNull();
        result.WorkerId.Should().NotBeNull();

        var json = await admin.GetStringAsync("/api/admin/workers", Ct);
        json.Should().NotContain(JoinToken).And.NotContainEquivalentOf("connection");
        var worker = JsonSerializer.Deserialize<List<WorkerVM>>(json, Json).Should().ContainSingle().Subject;
        worker.Id.Should().Be(result.WorkerId.GetValueOrDefault());
        worker.Name.Should().Be("node-a");
        worker.Version.Should().Be(ServerVersionText);
        worker.Gpus.Should().ContainSingle().Which.Should().BeEquivalentTo(new WorkerGpuVM { Id = IntelNode, Name = "Intel UHD Graphics 770", Vendor = GpuVendor.Intel });
        worker.Accelerators.Should().ContainSingle().Which.Should().BeEquivalentTo(new WorkerAcceleratorVM
        {
            Type = HardwareAccelerationType.QuickSync,
            Device = IntelNode,
            Vendor = GpuVendor.Intel,
            EncodesHdr = true,
            HasVulkanInterop = false
        });
        worker.MaxGpuTranscodes.Should().Be(2);
        worker.MaxCpuTranscodes.Should().Be(0);
        worker.RunningJobs.Should().Be(0);
        worker.PathMappings.Should().Equal("/media => /mnt/media");
        worker.ConnectedAt.Should().Be(_clock.GetUtcNow().UtcDateTime);
        worker.LastHeartbeatAt.Should().Be(worker.ConnectedAt);
        json.Should().Contain("\"type\":\"QuickSync\"").And.Contain("\"vendor\":\"Intel\"");

        _logs.From<WorkerRegistry>().Should().ContainSingle(log => log.Level == LogLevel.Information).Which.Message.Should().Be(
            $"Transcode worker node-a (version {ServerVersionText}) joined: Intel Quick Sync on {IntelNode} (10-bit HEVC); 2 GPU and 0 CPU transcode slots.");
    }

    [Theory]
    [InlineData("a-wrong-join-token")]
    [InlineData("")]
    public async Task A_wrong_or_missing_join_token_is_refused_before_the_hub_and_never_logged(string token)
    {
        await using var host = Host();
        using var admin = Admin(host);
        await using var link = Link(host, token);

        var start = () => link.StartAsync(Ct);

        var refused = await start.Should().ThrowAsync<HttpRequestException>();
        refused.Which.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await ListAsync(admin)).Should().BeEmpty();
        _logs.Entries.Should().Contain(log => log.Level == LogLevel.Warning && log.Message.StartsWith("Refused a transcode worker from", StringComparison.Ordinal));
        _logs.Entries.Should().NotContain(log => log.Message.Contains(JoinToken, StringComparison.Ordinal));
        if (token.Length > 0) _logs.Entries.Should().NotContain(log => log.Message.Contains(token, StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_worker_of_another_version_is_refused_with_both_versions_in_the_reason()
    {
        await using var host = Host();
        using var admin = Admin(host);
        await using var link = Link(host, JoinToken);
        await link.StartAsync(Ct);

        var result = await link.RegisterAsync(Registration(version: "0.0.1"), Ct);

        result.Accepted.Should().BeFalse();
        result.WorkerId.Should().BeNull();
        result.Reason.Should().Be($"The worker is version 0.0.1 and the server is version {ServerVersionText}. Run the worker image of the server's version.");
        (await ListAsync(admin)).Should().BeEmpty();
        _logs.From<WorkerRegistry>().Should().ContainSingle().Which.Should().Be(
            new CapturedLog(LogLevel.Warning, typeof(WorkerRegistry).FullName ?? string.Empty, $"Refused transcode worker node-a: {result.Reason}"));
    }

    [Fact]
    public async Task A_worker_of_another_version_is_refused_at_connect_with_409_and_the_servers_version()
    {
        await using var host = Host();
        using var admin = Admin(host);
        await using var link = Link(host, JoinToken, workerVersion: "0.0.1");

        var start = () => link.StartAsync(Ct);

        var refused = await start.Should().ThrowAsync<HttpRequestException>();
        refused.Which.StatusCode.Should().Be(HttpStatusCode.Conflict);
        link.RefusingServerVersion.Should().Be(ServerVersionText);
        (await ListAsync(admin)).Should().BeEmpty();
        _logs.Entries.Should().ContainSingle(log => log.Level == LogLevel.Warning && log.Message.StartsWith("Refused a transcode worker from", StringComparison.Ordinal))
            .Which.Message.Should().EndWith($"The worker is version 0.0.1 and the server is version {ServerVersionText}. Run the worker image of the server's version.");
    }

    [Fact]
    public async Task A_version_header_never_gets_past_a_wrong_join_token()
    {
        await using var host = Host();
        using var wrong = Bearer(host, "a-wrong-join-token");
        wrong.DefaultRequestHeaders.Add(WorkerProtocol.WorkerVersionHeader, "0.0.1");
        wrong.DefaultRequestHeaders.Add(WorkerProtocol.WorkerProtocolHeader, WorkerProtocol.Version.ToString(System.Globalization.CultureInfo.InvariantCulture));

        var response = await NegotiateAsync(wrong, WorkerProtocol.HubPath);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        response.Headers.Contains(WorkerProtocol.ServerVersionHeader).Should().BeFalse();
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("0.0.1", null)]
    [InlineData("0.0.1", "not-a-number")]
    public async Task A_worker_without_readable_version_headers_is_judged_when_it_registers(string? version, string? protocol)
    {
        await using var host = Host();
        using var worker = Bearer(host, JoinToken);
        if (version is not null) worker.DefaultRequestHeaders.Add(WorkerProtocol.WorkerVersionHeader, version);
        if (protocol is not null) worker.DefaultRequestHeaders.Add(WorkerProtocol.WorkerProtocolHeader, protocol);

        (await NegotiateAsync(worker, WorkerProtocol.HubPath)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task A_worker_that_speaks_another_protocol_is_refused()
    {
        await using var host = Host();
        await using var link = Link(host, JoinToken);
        await link.StartAsync(Ct);

        var result = await link.RegisterAsync(Registration(protocol: WorkerProtocol.Version + 1), Ct);

        result.Accepted.Should().BeFalse();
        result.Reason.Should().Contain($"protocol {WorkerProtocol.Version + 1}").And.Contain($"protocol {WorkerProtocol.Version}").And.Contain(ServerVersionText);
    }

    [Fact]
    public async Task A_worker_that_disconnects_leaves_the_list()
    {
        await using var host = Host();
        using var admin = Admin(host);
        await using var link = Link(host, JoinToken);
        await link.StartAsync(Ct);
        await link.RegisterAsync(Registration(), Ct);
        (await ListAsync(admin)).Should().ContainSingle();

        await link.StopAsync(Ct);

        await EventuallyAsync(async () => (await ListAsync(admin)).Count == 0, "the worker to leave the list");
        await EventuallyAsync(() => Task.FromResult(_logs.From<WorkerRegistry>().Any(log => log.Level == LogLevel.Information && log.Message == "Transcode worker node-a left: it disconnected.")), "the worker's leaving to be logged");
    }

    [Fact]
    public async Task Heartbeats_keep_a_worker_and_three_missed_ones_drop_it_and_close_its_connection()
    {
        await using var host = Host();
        using var admin = Admin(host);
        await using var link = Link(host, JoinToken);
        await link.StartAsync(Ct);
        await link.RegisterAsync(Registration(), Ct);

        _clock.Advance(TimeSpan.FromSeconds(10));
        await link.HeartbeatAsync(new WorkerHeartbeat(1), Ct);
        var beaten = (await ListAsync(admin)).Should().ContainSingle().Subject;
        beaten.LastHeartbeatAt.Should().Be(_clock.GetUtcNow().UtcDateTime);
        beaten.ConnectedAt.Should().Be(beaten.LastHeartbeatAt.AddSeconds(-10));
        beaten.RunningJobs.Should().Be(1);

        _clock.Advance(TimeSpan.FromSeconds(14));
        await Task.Delay(TranscodeWorkerWatchdog.SweepInterval * 2.5, Ct);
        (await ListAsync(admin)).Should().ContainSingle("14 s without a heartbeat is under three missed beats");
        link.Closed.IsCompleted.Should().BeFalse();

        _clock.Advance(TimeSpan.FromSeconds(2));
        await EventuallyAsync(async () => (await ListAsync(admin)).Count == 0, "the silent worker to be dropped");
        await link.Closed.WaitAsync(TimeSpan.FromSeconds(15), Ct);
        await EventuallyAsync(() => Task.FromResult(_logs.From<WorkerRegistry>().Any(log =>
            log.Message == "Transcode worker node-a left: no heartbeat for 16 s, so the server closed its connection.")), "the dropped worker to be logged");
    }

    [Fact]
    public async Task The_join_token_is_no_user_sign_in_and_a_user_token_is_no_worker_sign_in()
    {
        await using var host = Host();
        using var admin = Admin(host);
        using var user = User(host);
        using var worker = Bearer(host, JoinToken);

        (await admin.GetAsync("/api/admin/workers", Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await user.GetAsync("/api/admin/workers", Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await worker.GetAsync("/api/admin/workers", Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await user.GetAsync("/api/system/version", Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await worker.GetAsync("/api/system/version", Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        (await NegotiateAsync(user, "/hubs/Vora")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await NegotiateAsync(worker, "/hubs/Vora")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await NegotiateAsync(worker, WorkerProtocol.HubPath)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await NegotiateAsync(admin, WorkerProtocol.HubPath)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await NegotiateAsync(user, WorkerProtocol.HubPath)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Ten_wrong_join_tokens_shut_the_address_out_for_a_while_even_with_the_right_one()
    {
        await using var host = Host();
        using var wrong = Bearer(host, "a-wrong-join-token");
        using var right = Bearer(host, JoinToken);

        for (var attempt = 1; attempt <= WorkerJoinAttempts.PermitLimit; attempt++)
        {
            (await NegotiateAsync(wrong, WorkerProtocol.HubPath)).StatusCode.Should().Be(HttpStatusCode.Unauthorized, $"attempt {attempt} is within the limit");
        }

        (await NegotiateAsync(wrong, WorkerProtocol.HubPath)).StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        (await NegotiateAsync(right, WorkerProtocol.HubPath)).StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        _logs.Entries.Where(log => log.Level == LogLevel.Warning && log.Message.Contains("refused for up to 5 minutes", StringComparison.Ordinal))
            .Should().ContainSingle();
    }

    [Fact]
    public async Task The_workers_own_connection_registers_keeps_beating_and_leaves_cleanly_when_stopped()
    {
        await using var host = Host();
        using var admin = Admin(host);
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var connection = new ServerConnection(host.Server.BaseAddress, () => Link(host, JoinToken), FastTimings, NullLogger<ServerConnection>.Instance);

        var run = connection.RunAsync(Registration(), stopping.Token);
        await EventuallyAsync(async () => (await ListAsync(admin)).Count == 1, "the worker to register");
        _clock.Advance(TimeSpan.FromSeconds(1));
        await EventuallyAsync(
            async () => (await ListAsync(admin)).Single().LastHeartbeatAt == _clock.GetUtcNow().UtcDateTime,
            "a heartbeat after the clock moved");

        await stopping.CancelAsync();

        (await run.WaitAsync(TimeSpan.FromSeconds(15), Ct)).Should().Be(0);
        await EventuallyAsync(async () => (await ListAsync(admin)).Count == 0, "the stopped worker to leave");
        await EventuallyAsync(() => Task.FromResult(_logs.From<WorkerRegistry>().Any(log => log.Message == "Transcode worker node-a left: it disconnected.")), "the stopped worker's leaving to be logged");
    }

    [Fact]
    public async Task The_workers_own_connection_gives_up_at_once_on_a_version_the_server_refuses()
    {
        await using var host = Host();
        var workerLogs = new CapturedLogs();
        var connection = new ServerConnection(host.Server.BaseAddress, () => Link(host, JoinToken), FastTimings, LoggerInto(workerLogs));

        var exitCode = await connection.RunAsync(Registration(version: "0.0.1"), Ct).WaitAsync(TimeSpan.FromSeconds(15), Ct);

        exitCode.Should().Be(1);
        EndedOnItsOnlyRefusal(workerLogs).Message.Should().StartWith($"{host.Server.BaseAddress} refused this worker: ");
    }

    [Fact]
    public async Task The_workers_own_connection_gives_up_at_once_when_the_server_refuses_its_version_at_connect()
    {
        await using var host = Host();
        var workerLogs = new CapturedLogs();
        var connection = new ServerConnection(
            host.Server.BaseAddress, () => Link(host, JoinToken, workerVersion: "0.0.1"), FastTimings, LoggerInto(workerLogs));

        var exitCode = await connection.RunAsync(Registration(version: "0.0.1"), Ct).WaitAsync(TimeSpan.FromSeconds(15), Ct);

        exitCode.Should().Be(1);
        EndedOnItsOnlyRefusal(workerLogs).Message.Should().Be(
            $"{host.Server.BaseAddress} runs Vora {ServerVersionText} and this worker is version 0.0.1. Run the worker of the server's version.");
    }

    [Fact]
    public async Task The_workers_own_connection_gives_up_at_once_on_a_join_token_the_server_refuses()
    {
        await using var host = Host();
        var workerLogs = new CapturedLogs();
        var connection = new ServerConnection(host.Server.BaseAddress, () => Link(host, "a-wrong-join-token"), FastTimings, LoggerInto(workerLogs));

        var exitCode = await connection.RunAsync(Registration(), Ct).WaitAsync(TimeSpan.FromSeconds(15), Ct);

        exitCode.Should().Be(1);
        EndedOnItsOnlyRefusal(workerLogs).Message.Should().Be(
            $"{host.Server.BaseAddress} refused the join token. Set Vora__JoinToken to the server's Workers__JoinToken.");
    }

    private static ILogger<ServerConnection> LoggerInto(CapturedLogs logs) => new Logger<ServerConnection>(new LoggerFactory([logs]));

    private static CapturedLog EndedOnItsOnlyRefusal(CapturedLogs logs)
    {
        var refusal = logs.Entries.Should().ContainSingle(log => log.Level == LogLevel.Error).Which;
        logs.Entries.Last(log => log.Level >= LogLevel.Information).Should().Be(refusal, "nothing is tried after a refusal");
        return refusal;
    }
}
