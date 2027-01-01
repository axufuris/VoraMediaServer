using System.Globalization;

namespace Vora.Application.Books.Reading;

public static class EbookNarrationAddresses
{
    public const string TimesName = "narration.json";
    public const string TimesType = "application/vnd.vora.narration+json";
    public const string SoundFolder = "narration/";

    private static readonly EbookLink Times = new() { Href = TimesName, Type = TimesType, Rel = "narration" };

    public static IReadOnlyList<EbookLink> Links { get; } =
    [
        Times,
        new() { Href = SoundFolder + AudiobookStreaming.PlaylistName, Type = AudiobookStreaming.PlaylistContentType, Rel = "narration-audio" }
    ];

    public static EbookManifest WithoutNarration(this EbookManifest manifest) => manifest with { Links = manifest.Links.Except(Links).ToList() };

    public static EbookManifest ReadByAnAudiobook(this EbookManifest manifest) => manifest with { Links = [.. manifest.Links.Except(Links), Times] };

    public static (double Speed, string FileName)? Parse(string path)
    {
        if (!path.StartsWith(SoundFolder, StringComparison.Ordinal)) return null;
        return path[SoundFolder.Length..].Split('/') switch
        {
            [var fileName] => (1, fileName),
            [var speed, var fileName] when double.TryParse(speed, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var wanted)
                && ListeningRules.Speed(wanted) is { } playedAt => (playedAt, fileName),
            _ => null
        };
    }
}
