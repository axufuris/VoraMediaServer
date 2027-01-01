using Vora.Transcoding.Workers;

namespace Vora.Application.Workers;

public interface IWorkerChannel
{
    Task StartJobAsync(string connectionId, StartJob job, CancellationToken cancellationToken);

    Task StartListeningAsync(string connectionId, StartListening job, CancellationToken cancellationToken);

    Task StopJobAsync(string connectionId, Guid jobId, CancellationToken cancellationToken);

    Task<bool> SetPausedAsync(string connectionId, Guid jobId, bool paused, CancellationToken cancellationToken);
}
