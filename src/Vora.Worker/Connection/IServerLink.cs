using Vora.Transcoding.Workers;

namespace Vora.Worker.Connection;

internal interface IServerLink : IAsyncDisposable
{
    Task<Exception?> Closed { get; }

    Task StartAsync(CancellationToken cancellationToken);

    Task<WorkerRegistrationResult> RegisterAsync(WorkerRegistration registration, CancellationToken cancellationToken);

    Task HeartbeatAsync(WorkerHeartbeat heartbeat, CancellationToken cancellationToken);

    Task StopAsync(CancellationToken cancellationToken);
}
