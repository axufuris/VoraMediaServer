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
    ContinueWatchingTiles ContinueWatchingTiles,
    bool TitleLogos)
{
    public const int LargestBitrateMbps = 1000;
    public const int SmallestResolutionHeight = 144;
    public const int LargestResolutionHeight = 4320;

    public static readonly IReadOnlyList<int> SkipSteps = new[] { 5, 10, 15, 30 };
    public static readonly IReadOnlyList<int> VolumeSteps = new[] { 2, 5, 10 };

    public static readonly DeviceSettings Shipped = new(0, 0, 10, 30, 5, true, true, true, true, true, ContinueWatchingTiles.Posters, true);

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
            settings.ContinueWatchingTiles,
            settings.TitleLogos);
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
        ContinueWatchingTiles = ContinueWatchingTiles,
        TitleLogos = TitleLogos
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
    private const string TitleLogos = "titleLogos";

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
            TilesOr(TileStyle, defaults.ContinueWatchingTiles),
            BoolOr(TitleLogos, defaults.TitleLogos)),
        IntOr(MaxAudioChannels, 0));

    public DevicePlaybackBlob With(DeviceSettings settings, DeviceSettings defaults)
    {
        var current = Effective(defaults).Settings;
        var json = (JsonObject)_json.DeepClone();
        SetWhenChanged(json, Bitrate, settings.Bitrate, current.Bitrate);
        SetWhenChanged(json, MaxResolution, settings.MaxResolution, current.MaxResolution);
        var changesASkip = settings.SkipBackSeconds != current.SkipBackSeconds || settings.SkipForwardSeconds != current.SkipForwardSeconds;
        if (changesASkip && ChangedOneSkipStep() is not null)
        {
            Remove(json, OneSkipStepSeconds);
            Set(json, SkipBackSeconds, settings.SkipBackSeconds);
            Set(json, SkipForwardSeconds, settings.SkipForwardSeconds);
        }
        else
        {
            SetWhenChanged(json, SkipBackSeconds, settings.SkipBackSeconds, current.SkipBackSeconds);
            SetWhenChanged(json, SkipForwardSeconds, settings.SkipForwardSeconds, current.SkipForwardSeconds);
        }
        SetWhenChanged(json, VolumeStepPercent, settings.VolumeStepPercent, current.VolumeStepPercent);
        SetWhenChanged(json, SoundOnClick, settings.SoundOnClick, current.SoundOnClick);
        SetWhenChanged(json, SoundOnNavOpen, settings.SoundOnNavOpen, current.SoundOnNavOpen);
        SetWhenChanged(json, SoundOnMove, settings.SoundOnMove, current.SoundOnMove);
        SetWhenChanged(json, ConfirmExit, settings.ConfirmExit, current.ConfirmExit);
        SetWhenChanged(json, AutoPlayTrailers, settings.AutoPlayTrailers, current.AutoPlayTrailers);
        if (settings.ContinueWatchingTiles != current.ContinueWatchingTiles)
        {
            Set(json, TileStyle, settings.ContinueWatchingTiles.ToString());
        }
        SetWhenChanged(json, TitleLogos, settings.TitleLogos, current.TitleLogos);
        return new DevicePlaybackBlob(json);
    }

    public string ToJson() => _json.ToJsonString();

    public string Underneath(string saved, DeviceSettings defaults)
    {
        if (ObjectOf(saved) is not { } incoming) return saved;
        var oneStep = Has(incoming, SkipBackSeconds) || Has(incoming, SkipForwardSeconds) ? null : IntIn(incoming, OneSkipStepSeconds);
        var echoesTheOneStep = oneStep == Effective(defaults).Settings.SkipBackSeconds;
        if (echoesTheOneStep) Remove(incoming, OneSkipStepSeconds);
        var changesTheOneStep = oneStep is not null && !echoesTheOneStep;
        foreach (var (key, value) in _json)
        {
            if (Has(incoming, key) || (changesTheOneStep && IsSkipStep(key))) continue;
            incoming[key] = value?.DeepClone();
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

    private static int? IntIn(JsonObject json, string key) =>
        ValueOf(json, key) is JsonValue value && value.TryGetValue<int>(out var number) ? number : null;

    private int IntOr(string key, int fallback) =>
        ValueOf(_json, key) is JsonValue value && value.TryGetValue<int>(out var number) ? number : fallback;

    private bool BoolOr(string key, bool fallback) =>
        ValueOf(_json, key) is JsonValue value && value.TryGetValue<bool>(out var flag) ? flag : fallback;

    private ContinueWatchingTiles TilesOr(string key, ContinueWatchingTiles fallback) =>
        ValueOf(_json, key) is JsonValue value && value.TryGetValue<string>(out var name)
            ? Enum.GetValues<ContinueWatchingTiles>().FirstOrDefault(style => string.Equals(style.ToString(), name, StringComparison.OrdinalIgnoreCase), fallback)
            : fallback;

    private static bool Has(JsonObject json, string key) =>
        json.Any(property => string.Equals(property.Key, key, StringComparison.OrdinalIgnoreCase));

    private static bool IsSkipStep(string key) =>
        string.Equals(key, SkipBackSeconds, StringComparison.OrdinalIgnoreCase) || string.Equals(key, SkipForwardSeconds, StringComparison.OrdinalIgnoreCase);

    private static JsonNode? ValueOf(JsonObject json, string key) =>
        json.FirstOrDefault(property => string.Equals(property.Key, key, StringComparison.OrdinalIgnoreCase)).Value;

    private static void SetWhenChanged(JsonObject json, string key, int value, int current)
    {
        if (value != current) Set(json, key, value);
    }

    private static void SetWhenChanged(JsonObject json, string key, bool value, bool current)
    {
        if (value != current) Set(json, key, value);
    }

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
