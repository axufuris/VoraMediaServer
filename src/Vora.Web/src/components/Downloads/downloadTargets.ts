import type { BookFormat, BookListItem } from '../../api/Books/bookService';
import { bookService } from '../../api/Books/bookService';
import type { PlaylistDetailsVM, PlaylistItemVM } from '../../api/Collections/playlistService';
import { comicService, type ComicIssueItem } from '../../api/Comics/comicService';
import type { AlbumVM, TrackVM } from '../../api/Music/musicService';
import type { PodcastEpisodeVM } from '../../api/Podcasts/podcastService';
import type { DownloadGroupName } from '../../offline/downloadInfo';
import type { DownloadTarget } from '../../offline/downloadManager';
import { albumCover } from '../../utils/albumCover';
import { secureImageUrl } from '../../utils/secureImageUrl';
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
