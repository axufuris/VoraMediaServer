import type { ContinueWatchingTiles } from '../api/Users/profileService';

export const CONTINUE_WATCHING_TILES: readonly { value: ContinueWatchingTiles; label: string; detail: string }[] = [
    { value: 'Posters', label: 'Posters', detail: 'Each title\'s poster, like the rest of Home.' },
    { value: 'Wide', label: 'Wide', detail: 'Wide 16:9 pictures: each episode\'s own still, or a film\'s backdrop.' },
];

export const continueWatchingTilesOf = (value: string | null | undefined): ContinueWatchingTiles => value?.toLowerCase() === 'wide' ? 'Wide' : 'Posters';

export const continueWatchingTilesDetail = (tiles: ContinueWatchingTiles): string =>
    CONTINUE_WATCHING_TILES.find(choice => choice.value === tiles)?.detail ?? '';
