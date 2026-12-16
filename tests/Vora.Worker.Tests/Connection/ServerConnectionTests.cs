using System.Net;
using Microsoft.Extensions.Logging;
using Vora.Application.Settings;
using Vora.Domain.Enums;
using Vora.Transcoding.Workers;
using Vora.Worker.Connection;

namespace Vora.Worker.Tests.Connection;

public class ServerConnectionTests
{
    private static readonly Uri Server = new("http://vora:8080");

    private static readonly RunTimings Fast = new(
        Heartbeat: TimeSpan.FromMilliseconds(20),
        FirstRetry: TimeSpan.FromMilliseconds(10),
        MaxRetry: TimeSpan.FromMilliseconds(40),
        ConnectTimeout: TimeSpan.FromSeconds(5),
        StopTimeout: TimeSpan.FromSeconds(5));

    private static readonly WorkerRegistration Registration = new(
        "node-a",
        "1.4.0",
        WorkerProtocol.Version,
        [new WorkerGpu("0", "NVIDIA GeForce RTX 3060", GpuVendor.Nvidia)],
        [new WorkerAccelerator(HardwareAccelerationType.Nvidia, null, GpuVendor.Nvidia, EncodesHdr: true, HasVulkanInterop: false)],
        2,
        0,
        []);

    private readonly FakeServer _server = new();
    private readonly ListLogger<ServerConnection> _logger = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ServerConnection Connection() => new(Server, _server.Open, Fast, _logger);

    private static async Task UntilAsync(Func<bool> condition, string what)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException($"Waited 10 s for {what}.");
            await Task.Delay(5, Ct);
        }
    }

    private IEnumerable<string> Messages => _logger.Entries.Select(entry => entry.Message);

    [Fact]
    public async Task It_registers_sends_heartbeats_and_disconnects_cleanly_when_stopped()
    {
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var run = Connection().RunAsync(Registration, stopping.Token);

        await UntilAsync(() => _server.Links.SingleOrDefault()?.Heartbeats >= 3, "three heartbeats");
        await stopping.CancelAsync();

        (await run).Should().Be(WorkerProgram.Succeeded);
        var link = _server.Links.Should().ContainSingle().Subject;
        link.Registrations.Should().Equal(Registration);
        link.Stopped.Should().BeTrue();
        link.Disposed.Should().BeTrue();
        Messages.First().Should().Be("Connecting to http://vora:8080/ (attempt 1).");
        Messages.Should().ContainSingle(message => message.StartsWith("Registered with http://vora:8080/ as worker ", StringComparison.Ordinal));
        Messages.Last().Should().Be("Disconnected from http://vora:8080/.");
    }

    [Fact]
    public async Task A_refused_registration_is_logged_and_ends_the_run_without_trying_again()
    {
        const string reason = "The worker is version 1.3.0 and the server is version 1.4.0. Run the worker image of the server's version.";
        _server.Answer = _ => WorkerRegistrationResult.Refuse(reason);
        var connection = Connection();

        var exitCode = await connection.RunAsync(Registration, Ct);

        exitCode.Should().Be(WorkerProgram.Failed);
        var link = _server.Links.Should().ContainSingle().Subject;
        link.Stopped.Should().BeTrue();
        link.Heartbeats.Should().Be(0);
        _logger.Entries.Should().Contain((LogLevel.Error, $"http://vora:8080/ refused this worker: {reason}"));
        connection.RefusingServerVersion.Should().BeNull("only a version refusal names the version to follow");
    }

    [Fact]
    public async Task A_registration_refused_for_its_version_keeps_the_servers_version_to_follow()
    {
        _server.Answer = _ => WorkerRegistrationResult.RefuseVersion("Run the worker of the server's version.", "1.5.0");
        var connection = Connection();

        var exitCode = await connection.RunAsync(Registration, Ct);

        exitCode.Should().Be(WorkerProgram.Failed);
        connection.RefusingServerVersion.Should().Be("1.5.0");
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task A_refused_join_token_ends_the_run_without_trying_again(HttpStatusCode status)
    {
        _server.StartFailure = _ => new HttpRequestException("Response status code does not indicate success.", null, status);
        var connection = Connection();

        var exitCode = await connection.RunAsync(Registration, Ct);

        exitCode.Should().Be(WorkerProgram.Failed);
        connection.RefusingServerVersion.Should().BeNull();
        _server.Links.Should().ContainSingle().Which.Registrations.Should().BeEmpty();
        _logger.Entries.Should().Contain((LogLevel.Error, "http://vora:8080/ refused the join token. Set Vora__JoinToken to the server's Workers__JoinToken."));
    }

    [Theory]
    [InlineData("1.5.0", "http://vora:8080/ runs Vora 1.5.0 and this worker is version 1.4.0. Run the worker of the server's version.")]
    [InlineData(null, "http://vora:8080/ refused this worker's version 1.4.0. Run the worker of the server's version.")]
    public async Task A_version_refused_at_connect_ends_the_run_without_trying_again(string? serverVersion, string message)
    {
        _server.RefusingServerVersion = serverVersion;
        _server.StartFailure = _ => new HttpRequestException("Response status code does not indicate success.", null, HttpStatusCode.Conflict);
        var connection = Connection();

        var exitCode = await connection.RunAsync(Registration, Ct);

        exitCode.Should().Be(WorkerProgram.Failed);
        connection.RefusingServerVersion.Should().Be(serverVersion);
        _server.Links.Should().ContainSingle().Which.Registrations.Should().BeEmpty();
        _logger.Entries.Should().Contain((LogLevel.Error, message));
    }

    [Fact]
    public void Only_a_409_carries_the_servers_version_to_the_worker()
    {
        using var conflict = new HttpResponseMessage(HttpStatusCode.Conflict);
        conflict.Headers.Add(WorkerProtocol.ServerVersionHeader, " 1.5.0 ");
        using var unauthorized = new HttpResponseMessage(HttpStatusCode.Unauthorized);
        unauthorized.Headers.Add(WorkerProtocol.ServerVersionHeader, "1.5.0");
        using var bare = new HttpResponseMessage(HttpStatusCode.Conflict);

        ServerVersionCapture.ServerVersionOf(conflict).Should().Be("1.5.0");
        ServerVersionCapture.ServerVersionOf(unauthorized).Should().BeNull();
        ServerVersionCapture.ServerVersionOf(bare).Should().BeNull();
    }

    [Fact]
    public async Task A_server_it_cannot_reach_is_tried_again_with_growing_waits_until_it_answers()
    {
        _server.StartFailure = index => index switch
        {
            0 => new HttpRequestException("No such host is known."),
            1 => new HttpRequestException("Not found.", null, HttpStatusCode.NotFound),
            2 => new HttpRequestException("Too many requests.", null, HttpStatusCode.TooManyRequests),
            _ => null
        };
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var run = Connection().RunAsync(Registration, stopping.Token);

        await UntilAsync(() => _server.Links.Count == 4 && _server.Links[3].Heartbeats > 0, "the fourth attempt to register");
        await stopping.CancelAsync();

        (await run).Should().Be(WorkerProgram.Succeeded);
        _server.Links.Take(3).Should().OnlyContain(link => link.Registrations.Count == 0 && link.Disposed);
        _server.Links[3].Registrations.Should().ContainSingle();
        Messages.Should().ContainInOrder(
            "Connecting to http://vora:8080/ (attempt 1).",
            "Couldn't connect to http://vora:8080/: No such host is known.",
            "Connecting again in 0 s.",
            "Connecting to http://vora:8080/ (attempt 2).",
            "http://vora:8080/ doesn't accept transcode workers: the server needs Workers__Enabled=true and a Workers__JoinToken.",
            "Connecting to http://vora:8080/ (attempt 3).",
            "http://vora:8080/ is refusing this address for a few minutes after too many wrong join tokens.",
            "Connecting to http://vora:8080/ (attempt 4).");
        _logger.Entries.Where(entry => entry.Message.StartsWith("Connecting", StringComparison.Ordinal))
            .Should().OnlyContain(entry => entry.Level == LogLevel.Information);
    }

    [Fact]
    public async Task A_lost_connection_is_made_again_and_the_worker_registers_again()
    {
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var run = Connection().RunAsync(Registration, stopping.Token);
        await UntilAsync(() => _server.Links.SingleOrDefault()?.Heartbeats > 0, "the first heartbeat");

        _server.Links[0].Drop(new IOException("The server went away."));
        await UntilAsync(() => _server.Links.Count == 2 && _server.Links[1].Heartbeats > 0, "the worker to register again");
        await stopping.CancelAsync();

        (await run).Should().Be(WorkerProgram.Succeeded);
        _server.Links.Should().OnlyContain(link => link.Registrations.SequenceEqual(new[] { Registration }));
        _logger.Entries.Should().Contain((LogLevel.Warning, "Lost the connection to http://vora:8080/: The server went away."));
        Messages.Where(message => message.StartsWith("Connecting to", StringComparison.Ordinal))
            .Should().Equal("Connecting to http://vora:8080/ (attempt 1).", "Connecting to http://vora:8080/ (attempt 1).");
    }

    [Fact]
    public async Task A_heartbeat_that_fails_makes_the_connection_again()
    {
        _server.HeartbeatFails = index => index == 0;
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var run = Connection().RunAsync(Registration, stopping.Token);

        await UntilAsync(() => _server.Links.Count == 2 && _server.Links[1].Heartbeats > 0, "a second connection");
        await stopping.CancelAsync();

        (await run).Should().Be(WorkerProgram.Succeeded);
        _logger.Entries.Should().Contain((LogLevel.Warning, "Lost the connection to http://vora:8080/: The connection is not active."));
    }

    [Fact]
    public async Task Stopping_while_waiting_to_connect_again_ends_the_run()
    {
        _server.StartFailure = _ => new HttpRequestException("Connection refused.");
        var timings = Fast with { FirstRetry = TimeSpan.FromMinutes(5), MaxRetry = TimeSpan.FromMinutes(5) };
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var run = new ServerConnection(Server, _server.Open, timings, _logger).RunAsync(Registration, stopping.Token);

        await UntilAsync(() => Messages.Any(message => message.StartsWith("Connecting again in 300 s", StringComparison.Ordinal)), "the wait before trying again");
        await stopping.CancelAsync();

        (await run.WaitAsync(TimeSpan.FromSeconds(10), Ct)).Should().Be(WorkerProgram.Succeeded);
        _server.Links.Should().ContainSingle();
    }

    [Fact]
    public void The_wait_before_trying_again_doubles_from_one_second_up_to_thirty()
    {
        Enumerable.Range(1, 8).Select(failures => RunTimings.Default.RetryDelay(failures).TotalSeconds)
            .Should().Equal(1, 2, 4, 8, 16, 30, 30, 30);
        RunTimings.Default.Heartbeat.Should().Be(TimeSpan.FromSeconds(5));
        WorkerProtocol.HeartbeatTimeout.Should().Be(TimeSpan.FromSeconds(15));
    }

    [Fact]
    public void A_status_code_is_found_inside_wrapped_errors()
    {
        var unauthorized = new HttpRequestException("401", null, HttpStatusCode.Unauthorized);

        ServerConnection.StatusOf(unauthorized).Should().Be(HttpStatusCode.Unauthorized);
        ServerConnection.StatusOf(new InvalidOperationException("outer", unauthorized)).Should().Be(HttpStatusCode.Unauthorized);
        ServerConnection.StatusOf(new AggregateException(new IOException("first"), unauthorized)).Should().Be(HttpStatusCode.Unauthorized);
        ServerConnection.StatusOf(new IOException("no status")).Should().BeNull();
    }
}
