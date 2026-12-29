namespace Vora.Application.Streaming;

public interface IPlaybackAnnouncementGate
{
    Task<T> RunAsync<T>(Func<Task<T>> endOrReviveAndAnnounce);
}

public sealed class PlaybackAnnouncementGate : IPlaybackAnnouncementGate, IDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task<T> RunAsync<T>(Func<Task<T>> endOrReviveAndAnnounce)
    {
        await _gate.WaitAsync();
        try
        {
            return await endOrReviveAndAnnounce();
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose() => _gate.Dispose();
}
