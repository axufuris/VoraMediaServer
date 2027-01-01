using System.Text.RegularExpressions;
using Vora.Application.Media;
using Vora.Application.Settings;

namespace Vora.Application.Books.Stats;

public interface IReadingStatsManager
{
    Task<ReadingStatsVM> GetAsync(Guid profileId, int? year, string? timeZone, MediaAccessFilter access, CancellationToken cancellationToken = default);
}

public partial class ReadingStatsManager(IReadingStatsRepository repository, ISystemSettingsRepository settings) : IReadingStatsManager
{
    public async Task<ReadingStatsVM> GetAsync(Guid profileId, int? year, string? timeZone, MediaAccessFilter access, CancellationToken cancellationToken = default)
    {
        var finished = await repository.GetFinishedAsync(profileId, access, cancellationToken);
        var stats = ReadingStats.Build(finished, year, await ZoneAsync(timeZone));
        stats.WithoutDate = await repository.CountFinishedWithoutDateAsync(profileId, access, cancellationToken);
        return stats;
    }

    private async Task<TimeZoneInfo> ZoneAsync(string? timeZone) =>
        timeZone != null && ZoneName().IsMatch(timeZone) && ScheduleClock.IsKnown(timeZone)
            ? ScheduleClock.Resolve(timeZone)
            : ScheduleClock.Resolve((await settings.GetSettingsAsync()).ScheduleTimeZone);

    [GeneratedRegex(@"\A[A-Za-z][A-Za-z0-9_+\-]{0,31}(/[A-Za-z0-9_+\-]{1,32}){0,2}\z")]
    private static partial Regex ZoneName();
}
