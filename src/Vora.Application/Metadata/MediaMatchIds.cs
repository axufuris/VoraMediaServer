using System.Text.RegularExpressions;
using Vora.Domain.Entities.Media;
using Vora.Plugins.Dtos;
using Vora.Plugins.Providers.Local;

namespace Vora.Application.Metadata;

public sealed record MediaMatchIdQuery(string Source, string ExternalId, bool? IsTvShow);

public static partial class MediaMatchIds
{
    public const string Tmdb = "tmdb";
    public const string Tvdb = "tvdb";
    public const string Imdb = "imdb";

    [GeneratedRegex(@"\b(tt\d{5,})\b", RegexOptions.IgnoreCase)]
    private static partial Regex ImdbIdPattern();

    [GeneratedRegex(@"themoviedb\.org/(movie|tv)/(\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex TmdbUrlPattern();

    [GeneratedRegex(@"^\d+$")]
    private static partial Regex DigitsPattern();

    [GeneratedRegex(@"\s*[\[{](?:imdb|tmdb|tvdb)(?:id)?-[^\]}]*[\]}]", RegexOptions.IgnoreCase)]
    private static partial Regex ExternalIdTagPattern();

    [GeneratedRegex(@"\s*\((?:19|20)\d{2}\)\s*$")]
    private static partial Regex TrailingYearPattern();

    public static string? NormalizeSource(string? source) => source?.Trim().ToLowerInvariant() switch
    {
        Tmdb => Tmdb,
        Tvdb => Tvdb,
        Imdb => Imdb,
        _ => null
    };

    public static string? NormalizeId(string source, string? externalId)
    {
        var value = externalId?.Trim();
        if (string.IsNullOrEmpty(value)) return null;

        switch (source)
        {
            case Imdb:
                var imdb = ImdbIdPattern().Match(value);
                return imdb.Success ? imdb.Groups[1].Value.ToLowerInvariant() : null;
            case Tmdb:
                var tmdbUrl = TmdbUrlPattern().Match(value);
                if (tmdbUrl.Success) return tmdbUrl.Groups[2].Value;
                return DigitsPattern().IsMatch(value) ? value : null;
            case Tvdb:
                return DigitsPattern().IsMatch(value) ? value : null;
            default:
                return null;
        }
    }

    public static MediaMatchIdQuery? FromQuery(string? query)
    {
        var value = query?.Trim();
        if (string.IsNullOrEmpty(value)) return null;

        var imdb = ImdbIdPattern().Match(value);
        if (imdb.Success && (imdb.Value.Length == value.Length || value.Contains("imdb.com", StringComparison.OrdinalIgnoreCase)))
        {
            return new MediaMatchIdQuery(Imdb, imdb.Groups[1].Value.ToLowerInvariant(), null);
        }

        var tmdb = TmdbUrlPattern().Match(value);
        if (tmdb.Success)
        {
            var isTvShow = string.Equals(tmdb.Groups[1].Value, "tv", StringComparison.OrdinalIgnoreCase);
            return new MediaMatchIdQuery(Tmdb, tmdb.Groups[2].Value, isTvShow);
        }

        return null;
    }

    public static string CleanSearchTitle(string? title) => SearchTerms(title, null).Query;

    public static (string Query, int? Year) SearchTerms(string? title, int? year)
    {
        if (string.IsNullOrWhiteSpace(title)) return (string.Empty, year);
        var cleaned = ExternalIdTagPattern().Replace(title, string.Empty);
        cleaned = TrailingYearPattern().Replace(cleaned, string.Empty).Trim();
        return ReleaseNames.Read(cleaned) is { } release ? (release.Title, year ?? release.Year) : (cleaned, year);
    }

    public static string Label(string source) => source switch
    {
        Tmdb => "TMDB",
        Tvdb => "TVDB",
        Imdb => "IMDb",
        _ => source
    };

    public static ExternalIdSet IdsOf(MediaItem item) => ExternalIdSet.From(item.TmdbId, item.ImdbId, item.TvdbId);

    public static bool SameTitle(ExternalIdSet matchedBefore, ExternalIdSet chosen, MetadataResult found, string? metadataProviderId)
    {
        var after = LocalIdentity.Merge(chosen, LocalIdentity.Ids(found));
        foreach (var source in ComparedFirst(metadataProviderId))
        {
            var (before, now) = (IdOf(matchedBefore, source), IdOf(after, source));
            if (!string.IsNullOrWhiteSpace(before) && !string.IsNullOrWhiteSpace(now))
            {
                return string.Equals(before.Trim(), now.Trim(), StringComparison.OrdinalIgnoreCase);
            }
        }
        return false;
    }

    public static string? PinnedSource(ExternalIdSet ids, string? metadataProviderId) =>
        ComparedFirst(metadataProviderId).FirstOrDefault(source => !string.IsNullOrWhiteSpace(IdOf(ids, source)));

    public static string Describe(ExternalIdSet ids) =>
        string.Join(", ", new[] { Tmdb, Tvdb, Imdb }
            .Where(source => !string.IsNullOrWhiteSpace(IdOf(ids, source)))
            .Select(source => $"{Label(source)} {IdOf(ids, source)}"));

    private static string[] ComparedFirst(string? metadataProviderId) =>
        metadataProviderId == "tvdb_metadata" ? [Tvdb, Tmdb, Imdb] : [Tmdb, Tvdb, Imdb];

    private static string? IdOf(ExternalIdSet ids, string source) => source switch
    {
        Tmdb => ids.TmdbId,
        Tvdb => ids.TvdbId,
        _ => ids.ImdbId
    };

    public static ExternalIdSet Chosen(string source, string externalId, ExternalIdSet? duplicate)
    {
        var chosen = source switch
        {
            Tmdb => ExternalIdSet.From(tmdbId: externalId),
            Tvdb => ExternalIdSet.From(tvdbId: externalId),
            Imdb => ExternalIdSet.From(imdbId: externalId),
            _ => throw new ArgumentException($"Unknown match source '{source}'.", nameof(source))
        };
        return duplicate == null ? chosen : LocalIdentity.Merge(chosen, duplicate);
    }

    public static void Assign(MediaItem item, ExternalIdSet ids)
    {
        item.TmdbId = ids.TmdbId;
        item.ImdbId = ids.ImdbId;
        item.TvdbId = ids.TvdbId;
    }

    public static void Assign(MediaItem item, string source, string externalId)
    {
        switch (source)
        {
            case Tmdb:
                item.TmdbId = externalId;
                break;
            case Tvdb:
                item.TvdbId = externalId;
                break;
            case Imdb:
                item.ImdbId = externalId;
                break;
            default:
                throw new ArgumentException($"Unknown match source '{source}'.", nameof(source));
        }
    }
}
