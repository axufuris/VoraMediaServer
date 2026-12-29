using Vora.Domain.Entities.Media;
using Vora.Plugins;

namespace Vora.Application.Posters;

// Whether a title's poster overlay draws the Multi-Audio tag: it has audio in two
// or more different languages (docs/artwork-image-cache.md, "Multi-Audio tag").
// Tracks are counted by language, not by number, so a film with a 5.1 and a 2.0
// mix of the same English track, or a commentary track in English, is not
// multi-audio. A track with no language, or one tagged as undetermined, says
// nothing about the title and counts for none.
public static class OverlayAudioLanguages
{
    private static readonly HashSet<string> Unknown = new(StringComparer.OrdinalIgnoreCase)
    {
        "und", "undetermined", "unknown", "zxx", "mis", "mul",
    };

    public const string ElementType = "multi_audio";

    public static bool HasMultiple(IEnumerable<MediaAudioTrack> tracks) =>
        Known(tracks.Select(t => t.Language)).Count >= 2;

    public static HashSet<string> Known(IEnumerable<string?> trackLanguages)
    {
        var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var trackLanguage in trackLanguages)
        {
            var language = MetadataLanguageCodes.Normalize(trackLanguage);
            if (language is not null && !Unknown.Contains(language)) known.Add(language);
        }

        return known;
    }

    public static bool SeasonHasMultiple(IEnumerable<IEnumerable<string?>> episodeTrackLanguages)
    {
        var analysed = episodeTrackLanguages.Select(Known).Where(languages => languages.Count > 0).ToList();
        return analysed.Count > 0 && analysed.All(languages => languages.Count >= 2);
    }
}
