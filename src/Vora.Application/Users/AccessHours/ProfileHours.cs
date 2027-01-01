using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Vora.Application.Settings;

namespace Vora.Application.Users.AccessHours;

public sealed record ProfileHoursWindow(Guid ProfileId, string ProfileName, DayOfWeek Day, TimeSpan Start, TimeSpan End);

public sealed record HoursStatus(Guid ProfileId, string ProfileName, bool IsOpen, DateTime? OpensAt, DateTime? ClosesAt, string? Message);

public interface IProfileHours
{
    Task RefreshAsync(bool now = false);
    HoursStatus? StatusOf(Guid profileId);
    bool ClosedLongerThan(Guid profileId, TimeSpan grace);
    IReadOnlyList<HoursStatus> Closed();
}

// Only profiles with hours are kept, so one without any is a failed dictionary lookup and nothing more. The main
// profile of an admin account is never among them: whoever can change the hours can't be shut out by them.
public sealed class ProfileHours(IServiceScopeFactory scopes, TimeProvider time, ILogger<ProfileHours> logger) : IProfileHours, IDisposable
{
    private static readonly TimeSpan ReadEvery = TimeSpan.FromSeconds(30);

    private sealed record Limited(string Name, WeeklyHours Hours);

    private sealed record Snapshot(IReadOnlyDictionary<Guid, Limited> Profiles, TimeZoneInfo Zone, DateTimeOffset ReadAt);

    private readonly SemaphoreSlim _reading = new(1, 1);
    private volatile Snapshot? _snapshot;

    public async Task RefreshAsync(bool now = false)
    {
        if (!now && IsFresh()) return;

        // One request reads; the others go on with what was known. Only the first read ever is waited for.
        if (!await _reading.WaitAsync(now || _snapshot is null ? Timeout.Infinite : 0)) return;
        try
        {
            if (now || !IsFresh()) _snapshot = await ReadAsync();
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "The profiles' allowed hours could not be read; the last known ones stay in force.");
            _snapshot = (_snapshot ?? new Snapshot(new Dictionary<Guid, Limited>(), TimeZoneInfo.Utc, default)) with { ReadAt = time.GetUtcNow() };
        }
        finally
        {
            _reading.Release();
        }
    }

    public HoursStatus? StatusOf(Guid profileId) =>
        _snapshot is { } snapshot && snapshot.Profiles.TryGetValue(profileId, out var limited)
            ? Describe(profileId, limited, snapshot.Zone)
            : null;

    public bool ClosedLongerThan(Guid profileId, TimeSpan grace)
    {
        if (_snapshot is not { } snapshot || !snapshot.Profiles.TryGetValue(profileId, out var limited)) return false;
        var now = time.GetUtcNow().UtcDateTime;
        return !limited.Hours.IsOpen(Local(now, snapshot.Zone)) && !limited.Hours.IsOpen(Local(now - grace, snapshot.Zone));
    }

    public IReadOnlyList<HoursStatus> Closed() =>
        _snapshot is { } snapshot
            ? snapshot.Profiles.Select(entry => Describe(entry.Key, entry.Value, snapshot.Zone)).Where(status => !status.IsOpen).ToList()
            : [];

    public void Dispose() => _reading.Dispose();

    private bool IsFresh() => _snapshot is { } snapshot && time.GetUtcNow() - snapshot.ReadAt < ReadEvery;

    private async Task<Snapshot> ReadAsync()
    {
        using var scope = scopes.CreateScope();
        var windows = await scope.ServiceProvider.GetRequiredService<IUserRepository>().GetProfileHoursAsync();
        var zone = windows.Count == 0
            ? TimeZoneInfo.Utc
            : ScheduleClock.Resolve((await scope.ServiceProvider.GetRequiredService<ISystemSettingsRepository>().GetSettingsAsync()).ScheduleTimeZone);
        var profiles = windows
            .GroupBy(window => window.ProfileId)
            .ToDictionary(
                group => group.Key,
                group => new Limited(group.First().ProfileName, new WeeklyHours(group.Select(window => new HoursWindow(window.Day, window.Start, window.End)).ToList())));
        return new Snapshot(profiles, zone, time.GetUtcNow());
    }

    private HoursStatus Describe(Guid profileId, Limited limited, TimeZoneInfo zone)
    {
        var local = Local(time.GetUtcNow().UtcDateTime, zone);
        if (limited.Hours.IsOpen(local))
        {
            return new HoursStatus(profileId, limited.Name, true, null, ToUtc(limited.Hours.ClosesAt(local), zone), null);
        }

        var opens = limited.Hours.OpensAt(local);
        return new HoursStatus(profileId, limited.Name, false, ToUtc(opens, zone), null, HoursMessage.For(limited.Name, opens, local));
    }

    private static DateTime Local(DateTime utc, TimeZoneInfo zone) => TimeZoneInfo.ConvertTimeFromUtc(utc, zone);

    private static DateTime? ToUtc(DateTime? local, TimeZoneInfo zone) => local is { } wallTime ? ScheduleClock.ToUtc(wallTime, zone) : null;
}
