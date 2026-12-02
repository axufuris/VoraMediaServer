using Microsoft.AspNetCore.SignalR;
using Vora.Application.Workers;
using Vora.Transcoding.Workers;

namespace Vora.Api.Hubs;

public sealed class WorkerHub(IWorkerRegistry registry, IWorkerJobs jobs) : Hub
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

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        registry.Disconnected(Context.ConnectionId, exception);
        jobs.WorkerLeft(Context.ConnectionId, exception is null ? "the transcode worker disconnected" : $"the transcode worker's connection was lost ({exception.Message})");
        return base.OnDisconnectedAsync(exception);
    }
}
