import type { WatchlistItem } from '../../api/Watchlist/watchlistService';

// "Want to Read", or "Want to Listen" for an audiobook: the watchlist's name on a book.
export const wantedName = (type: string | undefined): string => (type === 'EBook' ? 'Want to Read' : 'Want to Listen');

export const wantedLabel = (type: string | undefined, isWanted: boolean): string =>
    `${isWanted ? 'Remove from' : 'Add to'} ${wantedName(type)}`;

export const isBookEntry = (item: WatchlistItem): boolean => item.type === 'EBook' || item.type === 'Audiobook';
