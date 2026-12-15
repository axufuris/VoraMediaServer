namespace Vora.Application.Podcasts;

public sealed record PodcastEpisodePlace(double PositionSeconds, bool IsPlayed, bool Hidden, DateTime LastListenedAt)
{
    public bool InContinueListening => !IsPlayed && !Hidden && PositionSeconds >= PodcastManager.ContinueListeningMinimumSeconds;
}

public sealed record PodcastPlaceSaved(PodcastEpisodePlace? Before, PodcastEpisodePlace After);
