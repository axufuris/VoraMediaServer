using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System.Collections.Concurrent;
using Vora.Application.Settings;
using Vora.Application.Settings.Schedules;

namespace Vora.Application.Users.AccessHours;

public sealed record ProfileHoursWindow(Guid ProfileId, string ProfileName, DayOfWeek Day, TimeSpan Start, TimeSpan End, string TimeZone);

public sealed record HoursStatus(Guid ProfileId, string ProfileName, bool IsOpen, DateTime? OpensAt, DateTime? ClosesAt, string? Message);

public interface IProfileHours
{
    Task RefreshAsync(bool now = false);
    HoursStatus? StatusOf(Guid profileId);
    bool ClosedLongerThan(Guid profileId, TimeSpan grace);
    IReadOnlyList<OpenTime>? OpenTimes(Guid profileId, int days);
    IReadOnlyList<HoursStatus> Closed();
}

// Only profiles with hours are kept, so one without any is a failed dictionary lookup and nothing more. The main
// profile of an account is never among them: it sets the hours of the others, so they can't shut it out.
public sealed class ProfileHours(IServiceScopeFactory scopes, TimeProvider time, ILogger<ProfileHours> logger, IViewerTimeZone? viewer = null) : IProfileHours, IDisposable
{
    private static readonly TimeSpan ReadEvery = TimeSpan.FromSeconds(30);

    private sealed record Limited(string Name, WeeklyHours Hours);

    private sealed record Snapshot(IReadOnlyDictionary<Guid, Limited> Profiles, DateTimeOffset ReadAt);

    private readonly SemaphoreSlim _reading = new(1, 1);
    private readonly ConcurrentDictionary<Guid, TimeZoneInfo> _lastSeenIn = new();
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
            _snapshot = (_snapshot ?? new Snapshot(new Dictionary<Guid, Limited>(), default)) with { ReadAt = time.GetUtcNow() };
        }
        finally
        {
            _reading.Release();
        }
    }

    public HoursStatus? StatusOf(Guid profileId)
    {
        if (_snapshot is not { } snapshot || !snapshot.Profiles.TryGetValue(profileId, out var limited)) return null;
        if (viewer?.Zone is { } zone) _lastSeenIn[profileId] = zone;
        return Describe(profileId, limited);
    }

    public bool ClosedLongerThan(Guid profileId, TimeSpan grace)
    {
        if (_snapshot is not { } snapshot || !snapshot.Profiles.TryGetValue(profileId, out var limited)) return false;
        var now = time.GetUtcNow().UtcDateTime;
        return !limited.Hours.IsOpen(now) && !limited.Hours.IsOpen(now - grace);
    }

    public IReadOnlyList<OpenTime>? OpenTimes(Guid profileId, int days) =>
        _snapshot is { } snapshot && snapshot.Profiles.TryGetValue(profileId, out var limited)
            ? limited.Hours.OpenTimes(time.GetUtcNow().UtcDateTime, days)
            : null;

    public IReadOnlyList<HoursStatus> Closed() =>
        _snapshot is { } snapshot
            ? snapshot.Profiles.Select(entry => Describe(entry.Key, entry.Value)).Where(status => !status.IsOpen).ToList()
            : [];

    public void Dispose() => _reading.Dispose();

    private bool IsFresh() => _snapshot is { } snapshot && time.GetUtcNow() - snapshot.ReadAt < ReadEvery;

    private async Task<Snapshot> ReadAsync()
    {
        using var scope = scopes.CreateScope();
        var windows = await scope.ServiceProvider.GetRequiredService<IUserRepository>().GetProfileHoursAsync();
        var server = windows.Count == 0 ? null : (await scope.ServiceProvider.GetRequiredService<ISystemSettingsRepository>().GetSettingsAsync()).ScheduleTimeZone;
        var view = ScheduleView.Of(server, null, time.GetUtcNow().UtcDateTime);
        var profiles = windows
            .GroupBy(window => window.ProfileId)
            .ToDictionary(
                group => group.Key,
                group => new Limited(group.First().ProfileName, new WeeklyHours(group.Select(window => new HoursWindow(window.Day, window.Start, window.End, view.ZoneOf(window.TimeZone))).ToList())));
        return new Snapshot(profiles, time.GetUtcNow());
    }

    // The sentence is in the time zone of whoever reads it. A player that is told to stop isn't asking, so for that
    // one it is the zone the profile last asked from, or else the one the hours were set in.
    private HoursStatus Describe(Guid profileId, Limited limited)
    {
        var now = time.GetUtcNow().UtcDateTime;
        if (limited.Hours.IsOpen(now)) return new HoursStatus(profileId, limited.Name, true, null, limited.Hours.ClosesAt(now), null);

        var opens = limited.Hours.OpensAt(now);
        var zone = _lastSeenIn.GetValueOrDefault(profileId) ?? limited.Hours.ZoneOfNextOpening(now) ?? TimeZoneInfo.Utc;
        return new HoursStatus(profileId, limited.Name, false, opens, null, HoursMessage.For(limited.Name, opens is { } at ? Local(at, zone) : null, Local(now, zone)));
    }

    private static DateTime Local(DateTime utc, TimeZoneInfo zone) => TimeZoneInfo.ConvertTimeFromUtc(utc, zone);
}
