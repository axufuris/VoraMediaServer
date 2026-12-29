namespace Vora.Plugins.Providers.Local;

public static class EpisodeTitleFallback
{
    public static string For(string showTitle, int seasonNumber, int episodeNumber, int? endEpisodeNumber) =>
        endEpisodeNumber is int last && last > episodeNumber
            ? $"{showTitle} - S{seasonNumber:D2}E{episodeNumber:D2}-E{last:D2}"
            : $"{showTitle} - S{seasonNumber:D2}E{episodeNumber:D2}";

    public static string Or(string? fileTitle, string showTitle, int seasonNumber, int episodeNumber, int? endEpisodeNumber) =>
        string.IsNullOrWhiteSpace(fileTitle) ? For(showTitle, seasonNumber, episodeNumber, endEpisodeNumber) : fileTitle;
}
