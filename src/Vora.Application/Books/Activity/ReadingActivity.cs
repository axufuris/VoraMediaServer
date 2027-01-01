using System.Collections.Concurrent;
using Vora.Application.Books.Stats;
using Vora.Application.Devices;

namespace Vora.Application.Books.Activity;

public sealed record ReadingDevice(string? Id, string? ClientName, string? DeviceName)
{
    public static ReadingDevice Of(string? id, DeviceIdentity identity) => new(id, identity.ClientName, identity.DeviceName);
}

public sealed record ReadingMoment
{
    public required Guid ProfileId { get; init; }
    public required Guid ItemId { get; init; }
    public required ReadingKind Kind { get; init; }
    public required ReadingDevice Device { get; init; }
    public double Progress { get; init; }
    public EbookPlaceSummary? Place { get; init; }
    public int? PageIndex { get; init; }
    public double? PositionSeconds { get; init; }
    public double? PlaybackSpeed { get; init; }
    public string? Voice { get; init; }
    public DateTime At { get; init; }
}

public interface IReadingActivity
{
    void Note(ReadingMoment moment, double? secondsAgo = null);
    IReadOnlyList<ReadingMoment> Current();
}

/// <summary>
/// Who is reading or listening right now, taken from the places the apps save anyway. It lives in memory only:
/// after a restart the next saved place brings everyone back.
/// </summary>
public sealed class ReadingActivity(TimeProvider clock) : IReadingActivity
{
    public static readonly TimeSpan ReadingLasts = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan ListeningLasts = TimeSpan.FromSeconds(75);
    private const int LongestName = 128;

    private readonly ConcurrentDictionary<(Guid Profile, string Device, bool IsListening), ReadingMoment> _latest = new();

    public void Note(ReadingMoment moment, double? secondsAgo = null)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var device = new ReadingDevice(Short(moment.Device.Id), Short(moment.Device.ClientName), Short(moment.Device.DeviceName));
        var noted = moment with { Device = device, Voice = Short(moment.Voice), At = EbookRules.ReadAt(secondsAgo, now) };
        foreach (var (key, old) in _latest)
        {
            if (!IsCurrent(old, now)) _latest.TryRemove(KeyValuePair.Create(key, old));
        }
        if (!IsCurrent(noted, now)) return;
        _latest.AddOrUpdate((noted.ProfileId, device.Id ?? device.DeviceName ?? string.Empty, IsListening(noted)), noted, (_, old) => old.At > noted.At ? old : noted);
    }

    public IReadOnlyList<ReadingMoment> Current()
    {
        var now = clock.GetUtcNow().UtcDateTime;
        return _latest.Values.Where(moment => IsCurrent(moment, now)).OrderByDescending(moment => moment.At).ToList();
    }

    private static bool IsListening(ReadingMoment moment) => moment.Kind == ReadingKind.Audiobook;

    private static bool IsCurrent(ReadingMoment moment, DateTime now) => now - moment.At <= (IsListening(moment) ? ListeningLasts : ReadingLasts);

    private static string? Short(string? name) =>
        string.IsNullOrWhiteSpace(name) ? null : name.Trim() is { Length: > LongestName } text ? text[..LongestName] : name.Trim();
}
