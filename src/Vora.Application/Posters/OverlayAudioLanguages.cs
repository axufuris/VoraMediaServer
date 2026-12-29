using Vora.Application.Streaming;
using Vora.Domain.Entities.Media;
using Vora.Plugins;

namespace Vora.Application.Posters;

// Whether a title's poster overlay draws the Multi-Audio tag: it has audio in two
// or more different languages (docs/artwork-image-cache.md, "Multi-Audio tag").
// Tracks are counted by language, not by number, so a film with a 5.1 and a 2.0
// mix of the same English track is not multi-audio, and a commentary track counts
// for none, whatever its language. A track with no language, or one tagged as
// undetermined, says nothing about the title and counts for none either.
public static class OverlayAudioLanguages
{
    private static readonly HashSet<string> Unknown = new(StringComparer.OrdinalIgnoreCase)
    {
        "und", "undetermined", "unknown", "zxx", "mis", "mul",
    };

    public const int SpecialsSeasonNumber = 0;

    public const string ElementType = "multi_audio";
    public const string ShowCanvas = "TvShow";
    public const string SeasonCanvas = "Season";

    public static bool IsRegularSeason(int seasonNumber) => seasonNumber != SpecialsSeasonNumber;

    public static bool HasMultiple(IEnumerable<MediaAudioTrack> tracks) =>
        Spoken(tracks.Select(t => (t.Language, t.Title))).Count >= 2;

    public static HashSet<string> Spoken(IEnumerable<(string? Language, string? Title)> tracks)
    {
        var spoken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (trackLanguage, title) in tracks)
        {
            if (PlaybackWish.IsCommentary(title)) continue;

            var language = MetadataLanguageCodes.Normalize(trackLanguage);
            if (language is not null && !Unknown.Contains(language)) spoken.Add(language);
        }

        return spoken;
    }

    public static bool SeasonHasMultiple(IEnumerable<HashSet<string>> episodeLanguages)
    {
        var checkedEpisodes = episodeLanguages.Where(languages => languages.Count > 0).ToList();
        return checkedEpisodes.Count > 0 && checkedEpisodes.All(languages => languages.Count >= 2);
    }

    public static SeriesMultiAudio Series(IEnumerable<SeriesAudioTrack> tracks)
    {
        var qualifying = tracks
            .GroupBy(t => (t.SeasonId, t.SeasonNumber))
            .Where(season => SeasonHasMultiple(season
                .GroupBy(t => t.EpisodeId)
                .Select(episode => Spoken(episode.Select(t => (t.Language, t.Title))))))
            .Select(season => season.Key)
            .ToList();

        return new SeriesMultiAudio(
            qualifying.Select(season => season.SeasonId).ToHashSet(),
            qualifying.Any(season => IsRegularSeason(season.SeasonNumber)));
    }
}

public sealed record SeriesAudioTrack(Guid SeasonId, int SeasonNumber, Guid EpisodeId, string? Language, string? Title);

public sealed record SeriesMultiAudio(IReadOnlySet<Guid> Seasons, bool Show)
{
    public List<Guid> PostersThatDiffer(SeriesMultiAudio other, Guid showId)
    {
        var posters = Seasons.Where(id => !other.Seasons.Contains(id))
            .Concat(other.Seasons.Where(id => !Seasons.Contains(id)))
            .ToList();
        if (Show != other.Show) posters.Add(showId);
        return posters;
    }
}

public sealed record SeriesPoster(Guid Id, Guid LibraryId, bool IsShow);
