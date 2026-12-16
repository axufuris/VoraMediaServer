using Vora.Transcoding.Workers;
using Vora.Worker.Jobs;

namespace Vora.Worker.Connection;

internal interface IServerLink : IJobReports, IAsyncDisposable
{
    Task<Exception?> Closed { get; }

    string? RefusingServerVersion { get; }

    void Receive(IJobHost jobs);

    Task StartAsync(CancellationToken cancellationToken);

    Task<WorkerRegistrationResult> RegisterAsync(WorkerRegistration registration, CancellationToken cancellationToken);

    Task HeartbeatAsync(WorkerHeartbeat heartbeat, CancellationToken cancellationToken);

    Task StopAsync(CancellationToken cancellationToken);
}
