using Vora.Application.Metadata;

namespace Vora.Application.Media;

public sealed record TvShowMergeKey(string Source, string Id)
{
    public static TvShowMergeKey? Of(string? tmdbId, string? imdbId) =>
        !string.IsNullOrEmpty(tmdbId) ? new TvShowMergeKey(MediaMatchIds.Tmdb, tmdbId)
        : !string.IsNullOrEmpty(imdbId) ? new TvShowMergeKey(MediaMatchIds.Imdb, imdbId)
        : null;
}
