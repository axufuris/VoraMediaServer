import type { PodcastFeedEpisodeVM } from '../api/Podcasts/podcastService';

export function episodeProgressPercent(episode: Pick<PodcastFeedEpisodeVM, 'isPlayed' | 'durationSeconds' | 'positionSeconds'>): number | undefined {
    if (episode.isPlayed || !episode.durationSeconds || episode.positionSeconds <= 5) return undefined;
    return Math.min(100, (episode.positionSeconds / episode.durationSeconds) * 100);
}
