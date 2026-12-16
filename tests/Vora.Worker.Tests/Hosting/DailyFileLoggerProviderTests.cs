using Microsoft.Extensions.Logging;
using Vora.Worker.Hosting;

namespace Vora.Worker.Tests.Hosting;

public sealed class DailyFileLoggerProviderTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "vora-worker-log-" + Guid.NewGuid().ToString("N"));
    private readonly Clock _clock = new(new DateTimeOffset(2026, 12, 16, 10, 0, 0, TimeSpan.Zero));

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static string Day(int day) => DailyFileLoggerProvider.FileNameFor(new DateOnly(2026, 12, day));

    [Fact]
    public void A_line_goes_to_the_file_for_its_day()
    {
        using (var provider = new DailyFileLoggerProvider(_folder, 14, _clock))
        {
            provider.CreateLogger("Vora.Worker").LogWarning("Connected to {Server}.", "http://nas:8080");
        }

        var text = File.ReadAllText(Path.Combine(_folder, Day(16)));
        text.Should().Contain("[WARNING] Vora.Worker: Connected to http://nas:8080.");
    }

    [Fact]
    public void A_new_day_starts_a_new_file()
    {
        using (var provider = new DailyFileLoggerProvider(_folder, 14, _clock))
        {
            var logger = provider.CreateLogger("Vora.Worker");
            logger.LogInformation("first");
            _clock.Now = _clock.Now.AddDays(1);
            logger.LogInformation("second");
        }

        File.ReadAllText(Path.Combine(_folder, Day(16))).Should().Contain("first").And.NotContain("second");
        File.ReadAllText(Path.Combine(_folder, Day(17))).Should().Contain("second");
    }

    [Fact]
    public void Files_older_than_the_kept_days_are_removed()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(Path.Combine(_folder, Day(1)), "old");
        File.WriteAllText(Path.Combine(_folder, Day(2)), "kept");
        File.WriteAllText(Path.Combine(_folder, "notes.txt"), "not a log");

        using (var provider = new DailyFileLoggerProvider(_folder, 14, _clock))
        {
            provider.CreateLogger("Vora.Worker").LogInformation("today");
        }

        File.Exists(Path.Combine(_folder, Day(1))).Should().BeFalse();
        File.Exists(Path.Combine(_folder, Day(2))).Should().BeTrue();
        File.Exists(Path.Combine(_folder, "notes.txt")).Should().BeTrue();
    }
}
