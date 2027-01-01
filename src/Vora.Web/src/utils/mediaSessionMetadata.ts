import type { PlayableMedia } from '../contexts/usePlayer';
import { thumbUrl } from './thumbnails';
import { songCreditsOf } from './trackSubtitle';

export const MEDIA_SESSION_CONTEXTS: readonly string[] = ['Music', 'Podcast', 'LiveRadio', 'Audiobook'];

export const MEDIA_SESSION_ARTWORK_WIDTH = 500;

const SERVER_ARTWORK = /^\/api\/artwork\/(custom|local|vora)\//;

export interface MediaSessionDetails {
    title: string;
    artist: string;
    album: string;
    artworkUrl?: string;
}

export function controlsMediaSession(media: PlayableMedia | null | undefined): media is PlayableMedia {
    return !!media && MEDIA_SESSION_CONTEXTS.includes(media.playbackContextType ?? '');
}

export function isSeekableInMediaSession(media: PlayableMedia): boolean {
    return media.playbackContextType !== 'LiveRadio';
}

export type MediaSessionSource = Pick<PlayableMedia, 'title' | 'subtitle' | 'artist' | 'album' | 'posterUrl' | 'playbackContextType'>;

export function mediaSessionDetailsFor(media: MediaSessionSource, serverUrl: string | undefined, pageUrl: string): MediaSessionDetails {
    const credits = media.playbackContextType === 'Music'
        ? songCreditsOf(media)
        : { artist: media.subtitle ?? '', album: '' };
    return {
        title: media.title,
        artist: credits.artist,
        album: credits.album,
        artworkUrl: artworkAddress(media.posterUrl, serverUrl, pageUrl),
    };
}

function artworkAddress(url: string | undefined, serverUrl: string | undefined, pageUrl: string): string | undefined {
    if (!url) return undefined;
    const sized = SERVER_ARTWORK.test(url) ? thumbUrl(url, MEDIA_SESSION_ARTWORK_WIDTH, 'poster') ?? url : url;
    const server = serverUrl?.replace(/\/+$/, '');
    if (server && sized.startsWith('/') && !sized.startsWith('//')) return server + sized;
    try {
        return new URL(sized, pageUrl).href;
    } catch {
        return undefined;
    }
}

export function positionStateFor(position: number, duration: number): MediaPositionState | null {
    if (!Number.isFinite(duration) || duration <= 0) return null;
    if (!Number.isFinite(position)) return null;
    return { duration, position: Math.min(Math.max(0, position), duration), playbackRate: 1 };
}
