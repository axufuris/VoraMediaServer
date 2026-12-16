using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging;

namespace Vora.Worker.Hosting;

internal sealed class DailyFileLoggerProvider(string folder, int keepDays, TimeProvider time) : ILoggerProvider
{
    public const string FilePrefix = "vora-worker-";
    private const string DateFormat = "yyyy-MM-dd";

    private readonly Lock _gate = new();
    private StreamWriter? _writer;
    private DateOnly _day;

    public ILogger CreateLogger(string categoryName) => new FileLogger(this, categoryName);

    public static string FileNameFor(DateOnly day) => FilePrefix + day.ToString(DateFormat, CultureInfo.InvariantCulture) + ".log";

    public void Write(string category, LogLevel level, string message, Exception? exception)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var line = new StringBuilder(256)
            .Append(now.ToString("O", CultureInfo.InvariantCulture))
            .Append(" [").Append(level.ToString().ToUpperInvariant()).Append("] ")
            .Append(category).Append(": ").Append(message);
        if (exception != null)
        {
            line.Append(Environment.NewLine).Append(exception);
        }

        lock (_gate)
        {
            try
            {
                if (WriterFor(DateOnly.FromDateTime(now)) is { } writer)
                {
                    writer.WriteLine(line.ToString());
                    writer.Flush();
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    private StreamWriter? WriterFor(DateOnly day)
    {
        if (_writer != null && day == _day)
        {
            return _writer;
        }

        _writer?.Dispose();
        _writer = null;
        Directory.CreateDirectory(folder);
        _day = day;
        _writer = new StreamWriter(new FileStream(Path.Combine(folder, FileNameFor(day)), FileMode.Append, FileAccess.Write, FileShare.Read), new UTF8Encoding(false));
        Prune(day);
        return _writer;
    }

    private void Prune(DateOnly today)
    {
        var oldest = today.AddDays(-keepDays);
        foreach (var file in Directory.EnumerateFiles(folder, FilePrefix + "*.log"))
        {
            var stamp = Path.GetFileNameWithoutExtension(file)[FilePrefix.Length..];
            if (DateOnly.TryParseExact(stamp, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) && day < oldest)
            {
                try
                {
                    File.Delete(file);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _writer?.Dispose();
            _writer = null;
        }
    }

    private sealed class FileLogger(DailyFileLoggerProvider provider, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(logLevel))
            {
                provider.Write(category, logLevel, formatter(state, exception), exception);
            }
        }
    }
}
