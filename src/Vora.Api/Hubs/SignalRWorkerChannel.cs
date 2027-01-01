using Microsoft.AspNetCore.SignalR;
using Vora.Application.Workers;
using Vora.Transcoding.Workers;

namespace Vora.Api.Hubs;

public sealed class SignalRWorkerChannel(IHubContext<WorkerHub> hub) : IWorkerChannel
{
    public Task StartJobAsync(string connectionId, StartJob job, CancellationToken cancellationToken) =>
        hub.Clients.Client(connectionId).SendAsync(WorkerProtocol.StartJobMethod, job, cancellationToken);

    public Task StartListeningAsync(string connectionId, StartListening job, CancellationToken cancellationToken) =>
        hub.Clients.Client(connectionId).SendAsync(WorkerProtocol.StartListeningMethod, job, cancellationToken);

    public Task StopJobAsync(string connectionId, Guid jobId, CancellationToken cancellationToken) =>
        hub.Clients.Client(connectionId).SendAsync(WorkerProtocol.StopJobMethod, new StopJob(jobId), cancellationToken);

    public Task<bool> SetPausedAsync(string connectionId, Guid jobId, bool paused, CancellationToken cancellationToken) =>
        paused
            ? hub.Clients.Client(connectionId).InvokeAsync<bool>(WorkerProtocol.PauseJobMethod, new PauseJob(jobId), cancellationToken)
            : hub.Clients.Client(connectionId).InvokeAsync<bool>(WorkerProtocol.ResumeJobMethod, new ResumeJob(jobId), cancellationToken);
}
