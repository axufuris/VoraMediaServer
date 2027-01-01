import type { DownloadQuality } from '../api/Downloads/downloadService';
import { mediaService, type Episode, type MediaItem } from '../api/Media/mediaService';
import type { DownloadGroupName } from './downloadInfo';
import type { DownloadTarget } from './downloadManager';
import { episodeName, episodePlace } from './videoDownload';

export const EPISODES_TO_KEEP = 3;

export interface KeptShow extends DownloadGroupName {
    quality: DownloadQuality;
    leftOut: string[];
}

type ShownEpisode = Pick<Episode, 'id' | 'title' | 'seasonNumber' | 'episodeNumber' | 'endEpisodeNumber' | 'posterUrl' | 'isPlayed'>;

export const showEpisodeTarget = (episode: ShownEpisode, show: DownloadGroupName, seasonNumber?: number): DownloadTarget => {
    const season = episode.seasonNumber ?? seasonNumber;
    return {
        id: episode.id,
        type: 'Episode',
        title: episodeName({ ...episode, seasonNumber: season }),
        line: show.title,
        coverUrl: episode.posterUrl ?? null,
        group: show,
        place: episodePlace(season ?? 0, episode.episodeNumber),
        isPlayed: episode.isPlayed,
    };
};

export const showOf = (media: MediaItem): DownloadGroupName | null => {
    if (media.type === 'TvShow') return { id: media.id, title: media.title };
    return media.type === 'Season' && media.tvShowId ? { id: media.tvShowId, title: media.tvShowTitle ?? media.title } : null;
};

export async function everyEpisode(show: MediaItem, serverId?: string): Promise<DownloadTarget[]> {
    const name = { id: show.id, title: show.title };
    if (show.episodes?.length) return show.episodes.map(episode => showEpisodeTarget(episode, name));
    const seasons = await Promise.all((show.seasons ?? []).map(season => mediaService.getMediaItem(season.id, serverId)));
    return seasons.flatMap(season => (season.episodes ?? []).map(episode => showEpisodeTarget(episode, name, season.seasonNumber)));
}

export async function nextEpisodes(showId: string, leftOut: string[] = [], serverId?: string): Promise<DownloadTarget[]> {
    const [show, upNext] = await Promise.all([mediaService.getMediaItem(showId, serverId), mediaService.getUpNext(showId, undefined, undefined, serverId)]);
    const inOrder = (await everyEpisode(show, serverId)).sort((a, b) => (a.place ?? 0) - (b.place ?? 0));
    const from = Math.max(0, inOrder.findIndex(({ id }) => id === upNext.nextItem?.id));
    return inOrder.slice(from).filter(({ id, isPlayed }) => !isPlayed && !leftOut.includes(id)).slice(0, EPISODES_TO_KEEP).map(target => ({ ...target, keptFor: showId }));
}
