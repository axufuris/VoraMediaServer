using System.Net;
using Microsoft.Extensions.Logging;
using Vora.Transcoding.Workers;
using Vora.Worker.Jobs;

namespace Vora.Worker.Connection;

internal sealed class ServerConnection(Uri server, Func<IServerLink> openLink, RunTimings timings, ILogger<ServerConnection> logger, IJobHost? jobs = null)
{
    public string? RefusingServerVersion { get; private set; }

    private enum SessionEnd
    {
        Stopped,
        Refused,
        Failed,
        Lost
    }

    public async Task<int> RunAsync(WorkerRegistration registration, CancellationToken stopping)
    {
        var attempt = 1;
        while (true)
        {
            logger.LogInformation("Connecting to {Server} (attempt {Attempt}).", server, attempt);
            var end = await SessionAsync(registration, stopping);
            if (end == SessionEnd.Stopped) return WorkerProgram.Succeeded;
            if (end == SessionEnd.Refused) return WorkerProgram.Failed;

            var delay = timings.RetryDelay(end == SessionEnd.Lost ? 1 : attempt);
            attempt = end == SessionEnd.Lost ? 1 : attempt + 1;
            logger.LogInformation("Connecting again in {Seconds:0.#} s.", delay.TotalSeconds);
            try
            {
                await Task.Delay(delay, stopping);
            }
            catch (OperationCanceledException)
            {
                logger.LogInformation("Stopped before connecting again.");
                return WorkerProgram.Succeeded;
            }
        }
    }

    private async Task<SessionEnd> SessionAsync(WorkerRegistration registration, CancellationToken stopping)
    {
        await using var link = openLink();
        if (jobs is not null) link.Receive(jobs);
        using (var connecting = CancellationTokenSource.CreateLinkedTokenSource(stopping))
        {
            connecting.CancelAfter(timings.ConnectTimeout);
            try
            {
                await link.StartAsync(connecting.Token);
            }
            catch (OperationCanceledException) when (stopping.IsCancellationRequested)
            {
                return SessionEnd.Stopped;
            }
            catch (OperationCanceledException)
            {
                logger.LogWarning("Couldn't connect to {Server} within {Seconds:0.#} s.", server, timings.ConnectTimeout.TotalSeconds);
                return SessionEnd.Failed;
            }
            catch (Exception ex)
            {
                return ConnectFailed(ex, link, registration);
            }
        }

        WorkerRegistrationResult result;
        try
        {
            result = await link.RegisterAsync(registration, stopping);
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested)
        {
            await DisconnectAsync(link);
            return SessionEnd.Stopped;
        }
        catch (Exception ex)
        {
            logger.LogWarning("{Server} didn't take the registration: {Reason}", server, ex.Message);
            return SessionEnd.Failed;
        }

        if (!result.Accepted)
        {
            logger.LogError("{Server} refused this worker: {Reason}", server, result.Reason ?? "it gave no reason.");
            RefusingServerVersion = result.ServerVersion;
            await DisconnectAsync(link);
            return SessionEnd.Refused;
        }

        logger.LogInformation(
            "Registered with {Server} as worker {WorkerId}; a heartbeat goes every {Seconds:0.#} s.",
            server,
            result.WorkerId,
            timings.Heartbeat.TotalSeconds);
        return await HeartbeatUntilEndAsync(link, stopping);
    }

    private async Task<SessionEnd> HeartbeatUntilEndAsync(IServerLink link, CancellationToken stopping)
    {
        while (true)
        {
            using (var wait = CancellationTokenSource.CreateLinkedTokenSource(stopping))
            {
                await Task.WhenAny(Task.Delay(timings.Heartbeat, wait.Token), link.Closed);
                await wait.CancelAsync();
            }

            if (stopping.IsCancellationRequested)
            {
                if (jobs is not null) await jobs.HandBackAllAsync();
                await DisconnectAsync(link);
                logger.LogInformation("Disconnected from {Server}.", server);
                return SessionEnd.Stopped;
            }
            if (link.Closed.IsCompleted)
            {
                var error = await link.Closed;
                logger.LogWarning("Lost the connection to {Server}: {Reason}", server, error?.Message ?? "the server closed it.");
                if (jobs is not null) await jobs.AbandonAllAsync();
                return SessionEnd.Lost;
            }

            try
            {
                await link.HeartbeatAsync(new WorkerHeartbeat(jobs?.RunningJobs ?? 0), stopping);
            }
            catch (OperationCanceledException) when (stopping.IsCancellationRequested)
            {
            }
            catch (Exception ex)
            {
                logger.LogWarning("Lost the connection to {Server}: {Reason}", server, ex.Message);
                if (jobs is not null) await jobs.AbandonAllAsync();
                return SessionEnd.Lost;
            }
        }
    }

    private SessionEnd ConnectFailed(Exception error, IServerLink link, WorkerRegistration registration)
    {
        switch (StatusOf(error))
        {
            case HttpStatusCode.Conflict when link.RefusingServerVersion is { } serverVersion:
                RefusingServerVersion = serverVersion;
                logger.LogError(
                    "{Server} runs Vora {ServerVersion} and this worker is version {WorkerVersion}. Run the worker of the server's version.",
                    server,
                    serverVersion,
                    registration.Version);
                return SessionEnd.Refused;
            case HttpStatusCode.Conflict:
                logger.LogError(
                    "{Server} refused this worker's version {WorkerVersion}. Run the worker of the server's version.",
                    server,
                    registration.Version);
                return SessionEnd.Refused;
            case HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden:
                logger.LogError(
                    "{Server} refused the join token. Set Vora__JoinToken to the server's Workers__JoinToken.",
                    server);
                return SessionEnd.Refused;
            case HttpStatusCode.NotFound:
                logger.LogWarning(
                    "{Server} doesn't accept transcode workers: the server needs Workers__Enabled=true and a Workers__JoinToken.",
                    server);
                return SessionEnd.Failed;
            case HttpStatusCode.TooManyRequests:
                logger.LogWarning(
                    "{Server} is refusing this address for a few minutes after too many wrong join tokens.",
                    server);
                return SessionEnd.Failed;
            default:
                logger.LogWarning("Couldn't connect to {Server}: {Reason}", server, error.Message);
                return SessionEnd.Failed;
        }
    }

    private async Task DisconnectAsync(IServerLink link)
    {
        using var timeout = new CancellationTokenSource(timings.StopTimeout);
        try
        {
            await link.StopAsync(timeout.Token);
        }
        catch (Exception ex)
        {
            logger.LogDebug("Disconnecting from {Server} didn't finish cleanly: {Reason}", server, ex.Message);
        }
    }

    public static HttpStatusCode? StatusOf(Exception? error)
    {
        while (error is not null)
        {
            if (error is HttpRequestException { StatusCode: { } status }) return status;
            if (error is AggregateException aggregate)
            {
                return aggregate.InnerExceptions.Select(StatusOf).FirstOrDefault(status => status is not null);
            }
            error = error.InnerException;
        }
        return null;
    }
}
