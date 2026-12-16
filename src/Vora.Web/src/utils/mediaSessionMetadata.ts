import type { PlayableMedia } from '../contexts/usePlayer';

export const MEDIA_SESSION_CONTEXTS: readonly string[] = ['Music', 'Podcast', 'LiveRadio'];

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

export type MediaSessionSource = Pick<PlayableMedia, 'title' | 'subtitle' | 'posterUrl' | 'playbackContextType'>;

export function mediaSessionDetailsFor(media: MediaSessionSource, baseUrl: string): MediaSessionDetails {
    const parts = (media.subtitle ?? '').split(' — ').map(part => part.trim()).filter(part => part.length > 0);
    const isMusic = media.playbackContextType === 'Music';
    return {
        title: media.title,
        artist: isMusic ? (parts[0] ?? '') : (media.subtitle ?? ''),
        album: isMusic ? parts.slice(1).join(' — ') : '',
        artworkUrl: absoluteUrl(media.posterUrl, baseUrl),
    };
}

function absoluteUrl(url: string | undefined, baseUrl: string): string | undefined {
    if (!url) return undefined;
    try {
        return new URL(url, baseUrl).href;
    } catch {
        return undefined;
    }
}

export function positionStateFor(position: number, duration: number): MediaPositionState | null {
    if (!Number.isFinite(duration) || duration <= 0) return null;
    if (!Number.isFinite(position)) return null;
    return { duration, position: Math.min(Math.max(0, position), duration), playbackRate: 1 };
}
