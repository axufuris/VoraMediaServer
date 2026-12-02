using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using Vora.Application.Logging;
using Vora.Application.Logging.ViewModels;

namespace Vora.Application.Tests.Logging;

public sealed class LogFileNameCultureTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "vora-log-names-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    private string LogFileFor(DateTime day) =>
        Path.Combine(_folder, "vora-" + day.ToString("yyyyMMdd", CultureInfo.InvariantCulture) + ".log");

    [Fact]
    public async Task Log_files_are_named_and_pruned_by_gregorian_dates_whatever_the_culture()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("th-TH");
            var ct = TestContext.Current.CancellationToken;
            var now = DateTime.UtcNow;
            Directory.CreateDirectory(_folder);
            var yesterday = LogFileFor(now.AddDays(-1));
            var expired = LogFileFor(now.AddDays(-30));
            await File.WriteAllTextAsync(yesterday, "kept", ct);
            await File.WriteAllTextAsync(expired, "pruned", ct);
            var today = LogFileFor(now);

            var sink = new LogFileSink(new LogFileSinkOptions { Directory = _folder, RetentionDays = 14 });
            await sink.StartAsync(ct);
            sink.Enqueue(new LogEntry(1, now, VoraLogLevel.Information, "Test", 0, "hello", null, null));
            var waited = Stopwatch.StartNew();
            while ((!File.Exists(today) || File.Exists(expired)) && waited.Elapsed < TimeSpan.FromSeconds(10))
            {
                await Task.Delay(20, ct);
            }
            await sink.StopAsync(ct);
            sink.Dispose();

            File.Exists(today).Should().BeTrue();
            File.Exists(yesterday).Should().BeTrue();
            File.Exists(expired).Should().BeFalse();
            Directory.EnumerateFiles(_folder).Select(Path.GetFileName).Should().BeEquivalentTo(Path.GetFileName(today), Path.GetFileName(yesterday));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Theory]
    [InlineData("json")]
    [InlineData("text")]
    public void An_exported_log_is_named_with_gregorian_digits_whatever_the_culture(string format)
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("th-TH");
            var buffer = Substitute.For<ILogBuffer>();
            buffer.Snapshot().Returns(new List<LogEntry>());
            var manager = new LogManager(buffer, new LogLevelOverrideProvider());
            var before = DateTime.UtcNow;

            using var export = manager.Export(new LogQueryRequest(), format, out _, out var fileName);

            var match = Regex.Match(fileName, @"^vora-logs-(\d{8}-\d{6})\.(json|txt)$");
            match.Success.Should().BeTrue(fileName);
            var stamp = DateTime.ParseExact(match.Groups[1].Value, "yyyyMMdd-HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
            stamp.Should().BeCloseTo(before, TimeSpan.FromMinutes(1));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }
}
