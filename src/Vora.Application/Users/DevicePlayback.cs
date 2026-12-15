using System.Text.Json;
using System.Text.Json.Nodes;
using Vora.Application.Users.ViewModels;
using Vora.Domain.Enums;

namespace Vora.Application.Users;

public sealed record DeviceSettings(
    int Bitrate,
    int MaxResolution,
    int SkipBackSeconds,
    int SkipForwardSeconds,
    int VolumeStepPercent,
    bool SoundOnClick,
    bool SoundOnNavOpen,
    bool SoundOnMove,
    bool ConfirmExit,
    bool AutoPlayTrailers,
    ContinueWatchingTiles ContinueWatchingTiles)
{
    public const int LargestBitrateMbps = 1000;
    public const int SmallestResolutionHeight = 144;
    public const int LargestResolutionHeight = 4320;

    public static readonly IReadOnlyList<int> SkipSteps = new[] { 5, 10, 15, 30 };
    public static readonly IReadOnlyList<int> VolumeSteps = new[] { 2, 5, 10 };

    public static readonly DeviceSettings Shipped = new(0, 0, 10, 30, 5, true, true, true, true, true, ContinueWatchingTiles.Posters);

    public static DeviceSettings From(DeviceSettingsVM settings)
    {
        if (settings.Bitrate < 0 || settings.Bitrate > LargestBitrateMbps)
        {
            throw new ArgumentException($"A bitrate cap is 0 (no cap) to {LargestBitrateMbps} Mbps.", nameof(settings));
        }
        if (settings.MaxResolution != 0 && (settings.MaxResolution < SmallestResolutionHeight || settings.MaxResolution > LargestResolutionHeight))
        {
            throw new ArgumentException($"A resolution cap is 0 (no cap) or a height from {SmallestResolutionHeight} to {LargestResolutionHeight}.", nameof(settings));
        }
        if (!SkipSteps.Contains(settings.SkipBackSeconds))
        {
            throw new ArgumentException($"'{settings.SkipBackSeconds}' is not a skip back step.", nameof(settings));
        }
        if (!SkipSteps.Contains(settings.SkipForwardSeconds))
        {
            throw new ArgumentException($"'{settings.SkipForwardSeconds}' is not a skip forward step.", nameof(settings));
        }
        if (!VolumeSteps.Contains(settings.VolumeStepPercent))
        {
            throw new ArgumentException($"'{settings.VolumeStepPercent}' is not a volume step.", nameof(settings));
        }
        if (!Enum.IsDefined(settings.ContinueWatchingTiles))
        {
            throw new ArgumentException($"'{settings.ContinueWatchingTiles}' is not a Continue Watching tile style.", nameof(settings));
        }

        return new DeviceSettings(
            settings.Bitrate,
            settings.MaxResolution,
            settings.SkipBackSeconds,
            settings.SkipForwardSeconds,
            settings.VolumeStepPercent,
            settings.SoundOnClick,
            settings.SoundOnNavOpen,
            settings.SoundOnMove,
            settings.ConfirmExit,
            settings.AutoPlayTrailers,
            settings.ContinueWatchingTiles);
    }

    public DeviceSettingsVM ToViewModel() => new()
    {
        Bitrate = Bitrate,
        MaxResolution = MaxResolution,
        SkipBackSeconds = SkipBackSeconds,
        SkipForwardSeconds = SkipForwardSeconds,
        VolumeStepPercent = VolumeStepPercent,
        SoundOnClick = SoundOnClick,
        SoundOnNavOpen = SoundOnNavOpen,
        SoundOnMove = SoundOnMove,
        ConfirmExit = ConfirmExit,
        AutoPlayTrailers = AutoPlayTrailers,
        ContinueWatchingTiles = ContinueWatchingTiles
    };
}

public sealed record EffectiveDevicePlayback(DeviceSettings Settings, int MaxAudioChannels);

public sealed class DevicePlaybackBlob
{
    private const string Bitrate = "bitrate";
    private const string MaxResolution = "maxResolution";
    private const string MaxAudioChannels = "maxAudioChannels";
    private const string SkipBackSeconds = "skipBackSeconds";
    private const string SkipForwardSeconds = "skipForwardSeconds";
    private const string OneSkipStepSeconds = "seekStepSeconds";
    private const int UnchangedOneSkipStep = 10;
    private const string VolumeStepPercent = "volumeStepPercent";
    private const string SoundOnClick = "soundOnClick";
    private const string SoundOnNavOpen = "soundOnNavOpen";
    private const string SoundOnMove = "soundOnMove";
    private const string ConfirmExit = "confirmExit";
    private const string AutoPlayTrailers = "autoPlayTrailers";
    private const string TileStyle = "continueWatchingTiles";

    private readonly JsonObject _json;

    private DevicePlaybackBlob(JsonObject json)
    {
        _json = json;
    }

    public static DevicePlaybackBlob Parse(string? json) => new(ObjectOf(json) ?? new JsonObject());

    public EffectiveDevicePlayback Effective(DeviceSettings defaults) => new(
        new DeviceSettings(
            IntOr(Bitrate, defaults.Bitrate),
            IntOr(MaxResolution, defaults.MaxResolution),
            IntOr(SkipBackSeconds, ChangedOneSkipStep() ?? defaults.SkipBackSeconds),
            IntOr(SkipForwardSeconds, ChangedOneSkipStep() ?? defaults.SkipForwardSeconds),
            IntOr(VolumeStepPercent, defaults.VolumeStepPercent),
            BoolOr(SoundOnClick, defaults.SoundOnClick),
            BoolOr(SoundOnNavOpen, defaults.SoundOnNavOpen),
            BoolOr(SoundOnMove, defaults.SoundOnMove),
            BoolOr(ConfirmExit, defaults.ConfirmExit),
            BoolOr(AutoPlayTrailers, defaults.AutoPlayTrailers),
            TilesOr(TileStyle, defaults.ContinueWatchingTiles)),
        IntOr(MaxAudioChannels, 0));

    public DevicePlaybackBlob With(DeviceSettings settings)
    {
        var json = (JsonObject)_json.DeepClone();
        Set(json, Bitrate, settings.Bitrate);
        Set(json, MaxResolution, settings.MaxResolution);
        Remove(json, OneSkipStepSeconds);
        Set(json, SkipBackSeconds, settings.SkipBackSeconds);
        Set(json, SkipForwardSeconds, settings.SkipForwardSeconds);
        Set(json, VolumeStepPercent, settings.VolumeStepPercent);
        Set(json, SoundOnClick, settings.SoundOnClick);
        Set(json, SoundOnNavOpen, settings.SoundOnNavOpen);
        Set(json, SoundOnMove, settings.SoundOnMove);
        Set(json, ConfirmExit, settings.ConfirmExit);
        Set(json, AutoPlayTrailers, settings.AutoPlayTrailers);
        Set(json, TileStyle, settings.ContinueWatchingTiles.ToString());
        return new DevicePlaybackBlob(json);
    }

    public string ToJson() => _json.ToJsonString();

    public string Underneath(string saved)
    {
        if (ObjectOf(saved) is not { } incoming) return saved;
        foreach (var (key, value) in _json)
        {
            if (!incoming.Any(property => string.Equals(property.Key, key, StringComparison.OrdinalIgnoreCase)))
            {
                incoming[key] = value?.DeepClone();
            }
        }
        return incoming.ToJsonString();
    }

    private static JsonObject? ObjectOf(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;

        try
        {
            return JsonNode.Parse(json) as JsonObject;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private int? ChangedOneSkipStep()
    {
        var step = IntOr(OneSkipStepSeconds, UnchangedOneSkipStep);
        return step != UnchangedOneSkipStep && DeviceSettings.SkipSteps.Contains(step) ? step : null;
    }

    private int IntOr(string key, int fallback) =>
        ValueOf(_json, key) is JsonValue value && value.TryGetValue<int>(out var number) ? number : fallback;

    private bool BoolOr(string key, bool fallback) =>
        ValueOf(_json, key) is JsonValue value && value.TryGetValue<bool>(out var flag) ? flag : fallback;

    private ContinueWatchingTiles TilesOr(string key, ContinueWatchingTiles fallback) =>
        ValueOf(_json, key) is JsonValue value && value.TryGetValue<string>(out var name)
            ? Enum.GetValues<ContinueWatchingTiles>().FirstOrDefault(style => string.Equals(style.ToString(), name, StringComparison.OrdinalIgnoreCase), fallback)
            : fallback;

    private static JsonNode? ValueOf(JsonObject json, string key) =>
        json.FirstOrDefault(property => string.Equals(property.Key, key, StringComparison.OrdinalIgnoreCase)).Value;

    private static void Set(JsonObject json, string key, JsonNode value)
    {
        Remove(json, key);
        json[key] = value;
    }

    private static void Remove(JsonObject json, string key)
    {
        foreach (var existing in json.Where(property => string.Equals(property.Key, key, StringComparison.OrdinalIgnoreCase)).Select(property => property.Key).ToList())
        {
            json.Remove(existing);
        }
    }
}
