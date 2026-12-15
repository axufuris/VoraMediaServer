import type { ContinueWatchingTiles } from '../api/Users/profileService';

export const CONTINUE_WATCHING_TILES: readonly { value: ContinueWatchingTiles; label: string; detail: string }[] = [
    { value: 'Posters', label: 'Posters', detail: 'Each title\'s poster, like the rest of Home.' },
    { value: 'Wide', label: 'Wide', detail: 'A wide picture of where you are: the episode\'s own still, or the film\'s backdrop.' },
];

export const continueWatchingTilesOf = (value: string | null | undefined): ContinueWatchingTiles => value === 'Wide' ? 'Wide' : 'Posters';
