using Microsoft.Extensions.Logging;
using Vora.Application.Logging;

namespace Vora.Application.Tests.Logging;

/// <summary>The real log pipeline without its file, so a test sees the lines the Logs page would show.</summary>
internal sealed class LogTap : IDisposable
{
    private readonly InMemoryLogBuffer _buffer = new();
    private readonly LogFileSink _file = new(new LogFileSinkOptions());

    public LogTap()
    {
        var levels = new LogLevelOverrideProvider();
        levels.SetOverride("Vora", VoraLogLevel.Trace);
        Factory = LoggerFactory.Create(builder => builder.SetMinimumLevel(LogLevel.Trace).AddProvider(new VoraLoggerProvider(_buffer, _file, levels)));
        Manager = new LogManager(_buffer, levels);
    }

    public ILoggerFactory Factory { get; }
    public LogManager Manager { get; }
    public IReadOnlyList<LogEntry> Lines => _buffer.Snapshot();

    public void Dispose()
    {
        Factory.Dispose();
        _file.Dispose();
    }
}
