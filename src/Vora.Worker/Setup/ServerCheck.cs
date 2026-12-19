using System.Net;
using Vora.Transcoding.Workers;
using Vora.Worker.Connection;

namespace Vora.Worker.Setup;

internal enum ServerCheckOutcome
{
    Joined = 0,
    Refused = 1,
    WrongToken = 3,
    OtherVersion = 4,
    Unreachable = 5,
    WorkersOff = 6,
    TooManyTries = 7
}

internal sealed record ServerCheckResult(ServerCheckOutcome Outcome, string Message);

internal static class ServerCheck
{
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    public static async Task<ServerCheckResult> RunAsync(RunSettings settings, Func<IServerLink> openLink, string workerVersion, TimeSpan answerWithin, CancellationToken cancellationToken)
    {
        var server = settings.ServerUrl.ToString();
        var noAnswer = new ServerCheckResult(ServerCheckOutcome.Unreachable, $"{server} did not answer within {answerWithin.TotalSeconds:0} seconds.");
        await using var link = openLink();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(answerWithin);
        try
        {
            await link.StartAsync(timeout.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return noAnswer;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return ConnectFailed(settings, ex, link.RefusingServerVersion, workerVersion);
        }

        try
        {
            var result = await link.RegisterAsync(Registration(settings, workerVersion), timeout.Token);
            if (result.Accepted)
            {
                return new ServerCheckResult(ServerCheckOutcome.Joined, $"{server} accepted this worker. Once installed, it joins as {settings.WorkerName}.");
            }
            return result.ServerVersion is { } serverVersion
                ? OtherVersion(server, serverVersion, workerVersion)
                : new ServerCheckResult(ServerCheckOutcome.Refused, $"{server} refused this worker: {result.Reason}");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return noAnswer;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new ServerCheckResult(ServerCheckOutcome.Unreachable, $"{server} dropped the connection: {ex.Message}");
        }
        finally
        {
            await StopQuietlyAsync(link);
        }
    }

    public static WorkerRegistration Registration(RunSettings settings, string workerVersion) =>
        new(settings.WorkerName, workerVersion, WorkerProtocol.Version, [], [], 0, 0, []);

    private static ServerCheckResult ConnectFailed(RunSettings settings, Exception error, string? serverVersion, string workerVersion)
    {
        var server = settings.ServerUrl.ToString();
        return ServerConnection.StatusOf(error) switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => new ServerCheckResult(
                ServerCheckOutcome.WrongToken,
                $"{server} refused the join token. Use the value of the server's Workers__JoinToken."),
            HttpStatusCode.Conflict => serverVersion is null
                ? new ServerCheckResult(ServerCheckOutcome.OtherVersion, $"{server} runs another version of Vora than this worker ({workerVersion}).")
                : OtherVersion(server, serverVersion, workerVersion),
            HttpStatusCode.NotFound => new ServerCheckResult(
                ServerCheckOutcome.WorkersOff,
                $"{server} answered, but its transcode workers are off. Set Workers__Enabled=true and Workers__JoinToken on the server and restart it."),
            HttpStatusCode.TooManyRequests => new ServerCheckResult(
                ServerCheckOutcome.TooManyTries,
                $"{server} refuses this PC for a few minutes after too many wrong join tokens. Wait 5 minutes and check again."),
            { } status => new ServerCheckResult(ServerCheckOutcome.Unreachable, $"{server} answered {(int)status} ({status}) at {settings.HubUrl}."),
            null => new ServerCheckResult(ServerCheckOutcome.Unreachable, $"Could not reach {server}: {error.Message}")
        };
    }

    private static ServerCheckResult OtherVersion(string server, string serverVersion, string workerVersion) => new(
        ServerCheckOutcome.OtherVersion,
        $"{server} runs Vora {serverVersion} and this worker is {workerVersion}. That is fine: once installed, the worker installs version {serverVersion} by itself.");

    private static Task StopQuietlyAsync(IServerLink link) =>
        link.StopAsync(CancellationToken.None).ContinueWith(stop => stop.Exception, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
}
