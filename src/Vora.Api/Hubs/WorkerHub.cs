using Microsoft.AspNetCore.SignalR;
using Vora.Application.Workers;
using Vora.Transcoding.Workers;

namespace Vora.Api.Hubs;

public sealed class WorkerHub(IWorkerRegistry registry, IWorkerJobs jobs, IWorkerListening listening) : Hub
{
    [HubMethodName(WorkerProtocol.RegisterMethod)]
    public WorkerRegistrationResult Register(WorkerRegistration registration) =>
        registry.Register(Context.ConnectionId, registration, Context.Abort);

    [HubMethodName(WorkerProtocol.HeartbeatMethod)]
    public void Heartbeat(WorkerHeartbeat heartbeat)
    {
        if (!registry.Heartbeat(Context.ConnectionId, heartbeat))
        {
            Context.Abort();
        }
    }

    [HubMethodName(WorkerProtocol.JobStartedMethod)]
    public void ReportJobStarted(JobStarted started) => jobs.Started(Context.ConnectionId, started);

    [HubMethodName(WorkerProtocol.JobProgressMethod)]
    public void ReportJobProgress(JobProgress progress) => jobs.Progressed(Context.ConnectionId, progress);

    [HubMethodName(WorkerProtocol.JobExitedMethod)]
    public void ReportJobExited(JobExited exited) => jobs.Exited(Context.ConnectionId, exited);

    [HubMethodName(WorkerProtocol.ListeningFailedMethod)]
    public void ReportListeningFailed(ListeningFailed failed) => listening.Failed(Context.ConnectionId, failed);

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        registry.Disconnected(Context.ConnectionId, exception);
        var reason = exception is null ? "the transcode worker disconnected" : $"the transcode worker's connection was lost ({exception.Message})";
        jobs.WorkerLeft(Context.ConnectionId, reason);
        listening.WorkerLeft(Context.ConnectionId, reason);
        return base.OnDisconnectedAsync(exception);
    }
}
