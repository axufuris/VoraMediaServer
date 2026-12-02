using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace Vora.Api.Tests.Infra;

internal sealed record CapturedLog(LogLevel Level, string Category, string Message);

internal sealed class CapturedLogs : ILoggerProvider
{
    private readonly ConcurrentQueue<CapturedLog> _entries = new();

    public IReadOnlyList<CapturedLog> Entries => _entries.ToList();

    public IReadOnlyList<CapturedLog> From<T>() => Entries.Where(entry => entry.Category == typeof(T).FullName).ToList();

    public ILogger CreateLogger(string categoryName) => new Logger(this, categoryName);

    public void Dispose()
    {
    }

    private sealed class Logger(CapturedLogs logs, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            logs._entries.Enqueue(new CapturedLog(logLevel, category, formatter(state, exception)));
    }
}
