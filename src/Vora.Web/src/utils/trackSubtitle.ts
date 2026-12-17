import type { PlayableMedia } from '../contexts/usePlayer';

// "Artist — Album", leaving out whichever part is missing. Building it inline
// with a template literal left a dangling separator: the artist-track lists
// passed an empty artist and the now-playing screen showed "— Cheshire Cat".
export function trackSubtitle(artist?: string | null, album?: string | null): string {
    return [artist, album]
        .map(part => part?.trim())
        .filter((part): part is string => !!part)
        .join(' — ');
}

export interface SongCredits {
    artist: string;
    album: string;
}

export function songCredits(artist?: string | null, album?: string | null): SongCredits {
    return { artist: artist?.trim() ?? '', album: album?.trim() ?? '' };
}

export function songCreditsOf(media: Pick<PlayableMedia, 'subtitle' | 'artist' | 'album'>): SongCredits {
    if (media.artist !== undefined || media.album !== undefined) return songCredits(media.artist, media.album);
    const [artist = '', ...album] = (media.subtitle ?? '').split(' — ').map(part => part.trim()).filter(part => part.length > 0);
    return { artist, album: album.join(' — ') };
}
