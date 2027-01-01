import type { BookFormat, BookListItem } from '../../api/Books/bookService';
import { bookService } from '../../api/Books/bookService';
import type { PlaylistDetailsVM, PlaylistItemVM } from '../../api/Collections/playlistService';
import { comicService, type ComicIssueItem } from '../../api/Comics/comicService';
import type { AlbumVM, TrackVM } from '../../api/Music/musicService';
import type { IptvRecordingSessionVM } from '../../api/Iptv/dvrService';
import { mediaService, type Episode, type MediaItem } from '../../api/Media/mediaService';
import type { PodcastEpisodeVM } from '../../api/Podcasts/podcastService';
import type { CommercialBreak, DownloadGroupName } from '../../offline/downloadInfo';
import type { DownloadTarget } from '../../offline/downloadManager';
import { episodeName, episodePlace, videoType } from '../../offline/videoDownload';
import { albumCover } from '../../utils/albumCover';
import { formatAiredAt } from '../../utils/dvrDisplay';
import { secureImageUrl } from '../../utils/secureImageUrl';
import { seasonEpisodeLabel, seasonName } from '../../utils/seasonLabel';
import { serverTimeMs } from '../../utils/serverTime';
import type { DownloadRequest } from './startDownload';

const PLACES_PER_DISC = 1000;

export const trackTarget = (track: TrackVM, album: AlbumVM): DownloadTarget => ({
    id: track.id,
    type: 'Track',
    title: track.title,
    line: track.artist || album.albumArtist || album.artistName,
    coverUrl: albumCover(album) ?? null,
    group: { id: album.id, title: album.title },
    place: (track.discNumber ?? 1) * PLACES_PER_DISC + track.trackNumber,
    lengthSeconds: track.durationSeconds,
});

export interface EpisodeShow {
    title: string;
    artworkUrl?: string;
    subscriptionId: string;
}

export const episodeTarget = (episode: PodcastEpisodeVM, show: EpisodeShow): DownloadTarget => ({
    id: episode.id,
    type: 'Podcast',
    title: episode.title,
    line: show.title,
    coverUrl: secureImageUrl(episode.artworkUrl || show.artworkUrl, 'poster') ?? null,
    group: { id: episode.showId, title: show.title },
    lengthSeconds: episode.durationSeconds,
    feedId: show.subscriptionId,
    positionSeconds: episode.positionSeconds,
    isPlayed: episode.isPlayed,
});

const bookTarget = (book: BookListItem): DownloadTarget =>
    ({ id: book.id, type: book.format === 'EBook' ? 'EBook' : 'Audiobook', title: book.title, line: book.authors ?? undefined, coverUrl: book.coverUrl });

const issueTarget = (issue: ComicIssueItem): DownloadTarget => ({ id: issue.id, type: 'Comic', title: issue.title, coverUrl: issue.coverUrl });

export const albumDownload = (album: AlbumVM, tracks: TrackVM[]): DownloadRequest => ({
    id: album.id,
    title: album.title,
    ids: tracks.map(({ id }) => id),
    load: () => Promise.resolve(tracks.map(track => trackTarget(track, album))),
});

export const bookSeriesDownload = (seriesId: string, title: string, format: BookFormat, serverId?: string): DownloadRequest => ({
    id: seriesId,
    title,
    load: async () => (await bookService.getAllBooks({ seriesId, format, sort: 'Series' }, serverId)).items.filter(book => !book.isProtected).map(bookTarget),
});

export const comicSeriesDownload = (seriesId: string, title: string, serverId?: string): DownloadRequest => ({
    id: seriesId,
    title,
    load: async () => (await comicService.getAllIssues({ seriesId }, serverId)).map(issueTarget),
});

function playlistTarget(item: PlaylistItemVM, group: DownloadGroupName): DownloadTarget | null {
    if (item.book) return item.book.isProtected ? null : bookTarget(item.book);
    if (item.comicIssue) return issueTarget(item.comicIssue);
    if (item.type === 'Movie' || item.type === 'Episode') {
        return {
            id: item.mediaItemId, type: item.type, title: item.type === 'Episode' ? episodeName(item) : item.title,
            line: item.tvShowTitle, coverUrl: item.posterUrl ?? null,
        };
    }
    if (item.type !== 'Track') return null;
    return {
        id: item.mediaItemId, type: 'Track', title: item.title, line: item.artistName, coverUrl: item.albumArtworkUrl ?? null, group, place: item.order, lengthSeconds: item.durationSeconds,
    };
}

export function playlistDownload(playlist: PlaylistDetailsVM): DownloadRequest | null {
    const group = { id: playlist.id, title: playlist.name };
    const targets = playlist.items.map(item => playlistTarget(item, group)).filter(target => target !== null);
    const different = [...new Map(targets.map(target => [target.id, target])).values()];
    return different.length > 0 ? { ...group, ids: different.map(({ id }) => id), load: () => Promise.resolve(different) } : null;
}

type ShownEpisode = Pick<Episode, 'id' | 'title' | 'seasonNumber' | 'episodeNumber' | 'endEpisodeNumber' | 'posterUrl'>;

const showEpisodeTarget = (episode: ShownEpisode, show: DownloadGroupName, seasonNumber?: number): DownloadTarget => {
    const season = episode.seasonNumber ?? seasonNumber;
    return {
        id: episode.id,
        type: 'Episode',
        title: episodeName({ ...episode, seasonNumber: season }),
        line: show.title,
        coverUrl: episode.posterUrl ?? null,
        group: show,
        place: episodePlace(season ?? 0, episode.episodeNumber),
    };
};

export function videoTarget(media: MediaItem): DownloadTarget | null {
    const type = videoType(media);
    if (!type || (media.mediaParts?.length ?? 0) === 0) return null;
    if (type !== 'Episode') return { id: media.id, type, title: media.title, coverUrl: media.posterUrl ?? null };
    return showEpisodeTarget({ ...media, episodeNumber: media.episodeNumber ?? 0 }, { id: media.tvShowId ?? media.id, title: media.tvShowTitle ?? '' });
}

async function everyEpisode(show: MediaItem, serverId?: string): Promise<DownloadTarget[]> {
    const name = { id: show.id, title: show.title };
    if (show.episodes?.length) return show.episodes.map(episode => showEpisodeTarget(episode, name));
    const seasons = await Promise.all((show.seasons ?? []).map(season => mediaService.getMediaItem(season.id, serverId)));
    return seasons.flatMap(season => (season.episodes ?? []).map(episode => showEpisodeTarget(episode, name, season.seasonNumber)));
}

export function showDownload(media: MediaItem, serverId?: string): DownloadRequest | null {
    if (media.type === 'TvShow') return { id: media.id, title: media.title, load: () => everyEpisode(media, serverId) };
    if (media.type !== 'Season' || !media.episodes?.length) return null;
    const show = { id: media.tvShowId ?? media.id, title: media.tvShowTitle ?? media.title };
    const targets = media.episodes.map(episode => showEpisodeTarget(episode, show, media.seasonNumber));
    return {
        id: media.id,
        title: [media.tvShowTitle, seasonName(media.seasonNumber, media.seasonName ?? media.title)].filter(Boolean).join(' · '),
        ids: targets.map(({ id }) => id),
        load: () => Promise.resolve(targets),
    };
}

function commercialsOf(json?: string): CommercialBreak[] | undefined {
    if (!json) return undefined;
    try {
        return JSON.parse(json) as CommercialBreak[];
    } catch {
        return undefined;
    }
}

export const recordingTarget = (recording: IptvRecordingSessionVM): DownloadTarget => {
    const number = recording.seasonNumber && recording.episodeNumber ? seasonEpisodeLabel(recording.seasonNumber, recording.episodeNumber) : null;
    return {
        id: recording.id,
        type: 'Recording',
        title: recording.title,
        line: [number, recording.episodeTitle, formatAiredAt(recording.startTime)].filter(Boolean).join(' · '),
        group: { id: `recordings-${recording.title}`, title: recording.title },
        place: serverTimeMs(recording.startTime),
        lengthSeconds: Math.max(0, (serverTimeMs(recording.endTime) - serverTimeMs(recording.startTime)) / 1000),
        commercials: commercialsOf(recording.commercialMarkersJson),
    };
};
