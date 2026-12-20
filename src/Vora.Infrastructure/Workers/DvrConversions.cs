using System.Collections.Concurrent;
using Vora.Application.Iptv;

namespace Vora.Infrastructure.Workers;

public sealed class DvrConversions : IDvrConversions
{
    public static readonly TimeSpan StopWait = TimeSpan.FromSeconds(30);

    private readonly ConcurrentDictionary<Guid, Conversion> _running = new();

    public Conversion Begin(Guid sessionId)
    {
        var conversion = new Conversion(this, sessionId);
        _running[sessionId] = conversion;
        return conversion;
    }

    public async Task StopAsync(Guid sessionId)
    {
        if (!_running.TryGetValue(sessionId, out var conversion)) return;

        conversion.Stop();
        try
        {
            await conversion.Ended.WaitAsync(StopWait);
        }
        catch (TimeoutException)
        {
        }
    }

    public sealed class Conversion : IDisposable
    {
        private readonly DvrConversions _owner;
        private readonly Guid _sessionId;
        private readonly CancellationTokenSource _stop = new();
        private readonly TaskCompletionSource _ended = new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal Conversion(DvrConversions owner, Guid sessionId)
        {
            _owner = owner;
            _sessionId = sessionId;
        }

        public CancellationToken Token => _stop.Token;

        internal Task Ended => _ended.Task;

        internal void Stop()
        {
            try
            {
                _stop.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
        }

        public void Dispose()
        {
            _owner._running.TryRemove(new KeyValuePair<Guid, Conversion>(_sessionId, this));
            _ended.TrySetResult();
            _stop.Dispose();
        }
    }
}
