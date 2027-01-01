import type { BookListItem } from '../api/Books/bookService';
import type { IptvChannelVM } from '../api/Iptv/iptvAdminService';
import type { IptvRecordingSessionVM } from '../api/Iptv/dvrService';
import { dvrPlaybackService } from '../api/Iptv/dvrPlaybackService';
import type { LibraryItem } from '../api/Media/libraryService';
import type { MediaItem } from '../api/Media/mediaService';
import { streamingService } from '../api/Streaming/streamingService';
import { musicService, type ArtistTrackVM, type MusicSource } from '../api/Music/musicService';
import type { PodcastFeedEpisodeVM } from '../api/Podcasts/podcastService';
import type { PlayableMedia } from '../contexts/usePlayer';
import { isEpisodeState, type DownloadedTitle, type DownloadInfo } from '../offline/downloadInfo';
import { audioQualityStore } from './audioQuality';
import { seasonEpisodeLabel } from './seasonLabel';
import { yearOf } from './serverTime';
import { StorageKeys } from './storageKeys';
import { serverVault } from './serverVault';
import { secureImageUrl } from './secureImageUrl';
import { songCredits, trackSubtitle } from './trackSubtitle';

const resolveServer = (serverId?: string) => (serverId ? serverVault.getServer(serverId) : serverVault.getActiveServer());

export function channelPlayable(channel: IptvChannelVM, nowPlaying: string | null | undefined, serverId?: string): PlayableMedia {
    const isRadio = channel.kind === 'Radio';
    return {
        id: channel.id,
        title: channel.name,
        subtitle: nowPlaying || channel.groupTitle || (isRadio ? 'Live Radio' : 'Live TV'),
        posterUrl: secureImageUrl(channel.logoUrl),
        streamUrl: channel.streamUrl,
        serverId: resolveServer(serverId)?.id,
        container: 'hls',
        playbackContextType: isRadio ? 'LiveRadio' : 'LiveTv',
    };
}

// The same resume rule as the Podcasts tab: a finished episode starts over,
// and a few seconds in counts as not started.
export function podcastPlayable(episode: PodcastFeedEpisodeVM, serverId?: string): PlayableMedia {
    return {
        id: episode.id,
        title: episode.title,
        subtitle: episode.showTitle,
        posterUrl: secureImageUrl(episode.artworkUrl || episode.showArtworkUrl, 'poster'),
        streamUrl: episode.audioUrl,
        serverId: resolveServer(serverId)?.id,
        container: 'audio',
        playbackContextType: 'Podcast',
        startPosition: episode.isPlayed ? 0 : (episode.positionSeconds > 5 ? episode.positionSeconds : 0),
    };
}

export function trackPlayable(track: LibraryItem, serverId?: string): PlayableMedia {
    const server = resolveServer(serverId);
    const baseUrl = server?.url || (import.meta.env.VITE_API_BASE_URL as string | undefined)?.replace(/\/api\/?$/, '') || '';
    return {
        id: track.id,
        title: track.title,
        subtitle: track.artist ?? '',
        ...songCredits(track.artist),
        posterUrl: track.posterUrl,
        streamUrl: musicService.getTrackStreamUrl(track.id, baseUrl, audioQualityStore.get()),
        serverId: server?.id,
        container: 'audio',
        playbackContextType: 'Music',
    };
}

export const savedTrackPlayable = (song: DownloadInfo, coverUrl: string | null, serverId?: string): PlayableMedia => ({
    id: song.id,
    title: song.title,
    subtitle: trackSubtitle(song.line, song.group?.title),
    ...songCredits(song.line, song.group?.title),
    posterUrl: coverUrl ?? undefined,
    streamUrl: '',
    serverId: resolveServer(serverId)?.id,
    container: 'audio',
    playbackContextType: 'Music',
});

export function savedEpisodePlayable({ info, state }: DownloadedTitle, coverUrl: string | null, streamUrl: string, serverId?: string): PlayableMedia {
    const at = state && isEpisodeState(state) && !state.isFinished ? state.positionSeconds : 0;
    return {
        id: info.id,
        title: info.title,
        subtitle: info.line,
        posterUrl: coverUrl ?? undefined,
        streamUrl,
        serverId: resolveServer(serverId)?.id,
        container: 'audio',
        playbackContextType: 'Podcast',
        startPosition: at > 5 ? at : 0,
    };
}

export function artistTrackPlayable(track: ArtistTrackVM, serverId?: string, source?: MusicSource, artistName?: string): PlayableMedia {
    const server = resolveServer(serverId);
    const baseUrl = server?.url || (import.meta.env.VITE_API_BASE_URL as string | undefined)?.replace(/\/api\/?$/, '') || '';
    return {
        id: track.id,
        title: track.title,
        subtitle: trackSubtitle(artistName ?? track.artist, track.albumTitle),
        ...songCredits(artistName ?? track.artist, track.albumTitle),
        posterUrl: track.albumArtworkUrl,
        streamUrl: musicService.getTrackStreamUrl(track.id, baseUrl, audioQualityStore.get()),
        serverId: server?.id,
        container: 'audio',
        playbackContextType: 'Music',
        musicSource: source,
    };
}

export async function recordingPlayable(recording: IptvRecordingSessionVM, fallbackSubtitle: string, serverId?: string): Promise<PlayableMedia> {
    const server = resolveServer(serverId);
    const { url } = await dvrPlaybackService.playDvrSession(recording.id, server?.id);
    return {
        id: recording.id,
        title: recording.title,
        subtitle: recording.episodeTitle || fallbackSubtitle,
        streamUrl: `${import.meta.env.VITE_API_URL || ''}${url}`,
        serverId: server?.id,
        container: 'mp4',
        playbackContextType: 'Dvr',
        commercialMarkers: recording.commercialMarkersJson ? JSON.parse(recording.commercialMarkersJson) : [],
    };
}

export async function savedRecordingPlayable({ id, title, line, parts, commercials }: DownloadInfo, serverId?: string): Promise<PlayableMedia> {
    const server = resolveServer(serverId);
    const { url } = await dvrPlaybackService.playDvrSession(id, server?.id);
    return {
        id,
        title,
        subtitle: line,
        streamUrl: url,
        serverId: server?.id,
        container: parts[0]?.name.split('.').at(-1) ?? 'mp4',
        playbackContextType: 'Dvr',
        commercialMarkers: commercials ?? [],
    };
}

export async function savedVideoPlayable(media: MediaItem, startPosition: number, serverId?: string): Promise<PlayableMedia> {
    const deviceId = localStorage.getItem(StorageKeys.deviceId) ?? 'unknown';
    const session = await streamingService.startSession(media.id, deviceId, startPosition, undefined, undefined, undefined, serverId);
    const isEpisode = media.type === 'Episode';
    return {
        id: media.id,
        title: media.title,
        subtitle: isEpisode && media.seasonNumber != null && media.episodeNumber != null
            ? `${seasonEpisodeLabel(media.seasonNumber, media.episodeNumber, { endEpisodeNumber: media.endEpisodeNumber })} - ${media.tvShowTitle}`
            : String(yearOf(media.releaseDate) ?? ''),
        posterUrl: media.posterUrl,
        backgroundUrl: media.backgroundUrl,
        ...session,
        startPosition,
        serverId,
        outputResolution: session.outputResolution ?? undefined,
        outputHdrType: session.outputHdrType ?? undefined,
        playbackContextType: isEpisode ? 'tvshow' : 'movie',
    };
}

export type PlayableBook = Pick<BookListItem, 'id' | 'title' | 'authors' | 'coverUrl'>;

export function bookPlayable(book: PlayableBook, serverId?: string, atSeconds?: number): PlayableMedia {
    return {
        id: book.id,
        title: book.title,
        subtitle: book.authors ?? '',
        posterUrl: book.coverUrl ?? undefined,
        streamUrl: '',
        serverId: resolveServer(serverId)?.id,
        container: 'audio',
        playbackContextType: 'Audiobook',
        startPosition: atSeconds,
    };
}
