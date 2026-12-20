extern alias worker;

using Microsoft.Extensions.Logging;
using Vora.Api.Tests.Infra;
using Vora.Application.Workers;
using worker::Vora.Worker.Connection;
using worker::Vora.Worker.Setup;
using static Vora.Api.Tests.Workers.WorkerTestKit;

namespace Vora.Api.Tests.Workers;

public sealed class ServerCheckTests(VoraApiTestFactory factory) : IClassFixture<VoraApiTestFactory>
{
    private readonly CapturedLogs _logs = new();

    private static readonly TimeSpan AnswerWithin = TimeSpan.FromMinutes(2);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static RunSettings Settings(Uri server, string token) =>
        new(server, token, "gaming-pc", RunSettings.DefaultMaxGpuTranscodes, RunSettings.DefaultMaxCpuTranscodes, []);

    [Fact]
    public async Task A_server_that_takes_the_worker_says_so_and_the_check_leaves_no_worker_behind()
    {
        await using var host = factory.WithWorkers(JoinToken, logs: _logs);
        using var admin = Admin(host);
        var settings = Settings(host.Server.BaseAddress, JoinToken);

        var result = await ServerCheck.RunAsync(settings, () => Link(host, JoinToken), ServerVersionText, AnswerWithin, Ct);

        result.Should().Be(new ServerCheckResult(ServerCheckOutcome.Joined, $"{host.Server.BaseAddress} accepted this worker. Once installed, it joins as gaming-pc."));
        await EventuallyAsync(async () => (await ListAsync(admin)).Count == 0, "the checking worker to leave");
        _logs.From<WorkerRegistry>().Should().Contain(log => log.Level == LogLevel.Information && log.Message.StartsWith("Transcode worker gaming-pc", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_wrong_join_token_is_named_as_such()
    {
        await using var host = factory.WithWorkers(JoinToken);

        var result = await ServerCheck.RunAsync(Settings(host.Server.BaseAddress, "a-wrong-join-token"), () => Link(host, "a-wrong-join-token"), ServerVersionText, AnswerWithin, Ct);

        result.Outcome.Should().Be(ServerCheckOutcome.WrongToken);
        result.Message.Should().Be($"{host.Server.BaseAddress} refused the join token. Use the value of the server's Workers__JoinToken.");
    }

    [Fact]
    public async Task A_worker_of_another_version_hears_the_servers_version_and_that_it_will_follow_it()
    {
        await using var host = factory.WithWorkers(JoinToken);

        var result = await ServerCheck.RunAsync(Settings(host.Server.BaseAddress, JoinToken), () => Link(host, JoinToken, workerVersion: "0.0.1"), "0.0.1", AnswerWithin, Ct);

        result.Should().Be(new ServerCheckResult(
            ServerCheckOutcome.OtherVersion,
            $"{host.Server.BaseAddress} runs Vora {ServerVersionText} and this worker is 0.0.1. That is fine: once installed, the worker installs version {ServerVersionText} by itself."));
    }

    [Fact]
    public async Task A_version_refused_at_registration_by_an_older_server_is_told_the_same_way()
    {
        await using var host = factory.WithWorkers(JoinToken);

        var result = await ServerCheck.RunAsync(Settings(host.Server.BaseAddress, JoinToken), () => Link(host, JoinToken), "0.0.1", AnswerWithin, Ct);

        result.Outcome.Should().Be(ServerCheckOutcome.OtherVersion);
        result.Message.Should().StartWith($"{host.Server.BaseAddress} runs Vora {ServerVersionText} and this worker is 0.0.1.");
    }

    [Fact]
    public async Task A_server_with_workers_off_is_told_how_to_turn_them_on()
    {
        var result = await ServerCheck.RunAsync(Settings(factory.Server.BaseAddress, JoinToken), () => Link(factory, JoinToken), ServerVersionText, AnswerWithin, Ct);

        result.Should().Be(new ServerCheckResult(
            ServerCheckOutcome.WorkersOff,
            $"{factory.Server.BaseAddress} answered, but its transcode workers are off. Set Workers__Enabled=true and Workers__JoinToken on the server and restart it."));
    }
}
