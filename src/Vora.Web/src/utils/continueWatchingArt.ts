import type { ContinueWatchingTiles } from '../api/Users/profileService';
import type { MediaCardImageFit, MediaCardShape, MediaCardSize } from '../components/Client/Primitives/MediaCard';

export interface ContinueWatchingArtItem {
    type: string;
    posterUrl?: string | null;
    backgroundUrl?: string | null;
    stillUrl?: string | null;
}

export interface ContinueWatchingArt {
    imageUrl: string | null;
    imageFit: MediaCardImageFit;
    shape: MediaCardShape;
    size: MediaCardSize;
}

export function continueWatchingArt(item: ContinueWatchingArtItem, tiles: ContinueWatchingTiles): ContinueWatchingArt {
    if (tiles === 'Posters') return { imageUrl: item.posterUrl || item.backgroundUrl || null, imageFit: 'cover', shape: 'poster', size: 'md' };
    const wide = item.type === 'Episode' ? (item.stillUrl || item.backgroundUrl) : item.backgroundUrl;
    if (wide) return { imageUrl: wide, imageFit: 'cover', shape: 'still', size: 'video' };
    return { imageUrl: item.posterUrl || null, imageFit: 'portrait', shape: 'still', size: 'video' };
}
