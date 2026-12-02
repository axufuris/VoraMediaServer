using Microsoft.AspNetCore.SignalR;
using Vora.Application.Workers;
using Vora.Transcoding.Workers;

namespace Vora.Api.Hubs;

public sealed class WorkerHub(IWorkerRegistry registry) : Hub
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

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        registry.Disconnected(Context.ConnectionId, exception);
        return base.OnDisconnectedAsync(exception);
    }
}
