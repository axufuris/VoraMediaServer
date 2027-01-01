using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Vora.Transcoding.Workers;
using Vora.Worker.Connection;
using Vora.Worker.Jobs;

namespace Vora.Worker.Tests.Connection;

internal sealed class FakeServer
{
    private readonly List<FakeLink> _links = [];

    public Func<int, Exception?> StartFailure { get; set; } = _ => null;

    public Func<WorkerRegistration, WorkerRegistrationResult> Answer { get; set; } = _ => WorkerRegistrationResult.Accept(Guid.NewGuid());

    public Func<int, bool> HeartbeatFails { get; set; } = _ => false;

    public string? RefusingServerVersion { get; set; }

    public IReadOnlyList<FakeLink> Links
    {
        get { lock (_links) return _links.ToList(); }
    }

    public IServerLink Open()
    {
        lock (_links)
        {
            var link = new FakeLink(this, _links.Count);
            _links.Add(link);
            return link;
        }
    }
}

internal sealed class FakeLink(FakeServer server, int index) : IServerLink
{
    private readonly TaskCompletionSource<Exception?> _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly List<WorkerRegistration> _registrations = [];
    private int _heartbeats;

    public int Index { get; } = index;

    public bool Started { get; private set; }

    public bool Stopped { get; private set; }

    public bool Disposed { get; private set; }

    public int Heartbeats => Volatile.Read(ref _heartbeats);

    public WorkerHeartbeat? LastHeartbeat { get; private set; }

    public IReadOnlyList<WorkerRegistration> Registrations
    {
        get { lock (_registrations) return _registrations.ToList(); }
    }

    public Task<Exception?> Closed => _closed.Task;

    public string? RefusingServerVersion => server.RefusingServerVersion;

    public IJobHost? Jobs { get; private set; }

    public ConcurrentQueue<object> Reports { get; } = new();

    public void Receive(IJobHost jobs) => Jobs = jobs;

    public Task JobStartedAsync(JobStarted started, CancellationToken cancellationToken) => Report(started);

    public Task JobProgressAsync(JobProgress progress, CancellationToken cancellationToken) => Report(progress);

    public Task JobExitedAsync(JobExited exited, CancellationToken cancellationToken) => Report(exited);

    public Task ListeningFailedAsync(ListeningFailed failed, CancellationToken cancellationToken) => Report(failed);

    private Task Report(object message)
    {
        Reports.Enqueue(message);
        return Task.CompletedTask;
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (server.StartFailure(Index) is { } failure) return Task.FromException(failure);
        Started = true;
        return Task.CompletedTask;
    }

    public Task<WorkerRegistrationResult> RegisterAsync(WorkerRegistration registration, CancellationToken cancellationToken)
    {
        lock (_registrations) _registrations.Add(registration);
        return Task.FromResult(server.Answer(registration));
    }

    public Task HeartbeatAsync(WorkerHeartbeat heartbeat, CancellationToken cancellationToken)
    {
        if (server.HeartbeatFails(Index)) return Task.FromException(new InvalidOperationException("The connection is not active."));
        LastHeartbeat = heartbeat;
        Interlocked.Increment(ref _heartbeats);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        Stopped = true;
        _closed.TrySetResult(null);
        return Task.CompletedTask;
    }

    public void Drop(Exception? error) => _closed.TrySetResult(error);

    public ValueTask DisposeAsync()
    {
        Disposed = true;
        return ValueTask.CompletedTask;
    }
}

internal sealed class ListLogger<T> : ILogger<T>
{
    private readonly List<(LogLevel Level, string Message)> _entries = [];

    public IReadOnlyList<(LogLevel Level, string Message)> Entries
    {
        get { lock (_entries) return _entries.ToList(); }
    }

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        lock (_entries) _entries.Add((logLevel, formatter(state, exception)));
    }
}
