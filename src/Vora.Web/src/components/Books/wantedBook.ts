import type { WatchlistItem } from '../../api/Watchlist/watchlistService';
import { isReadingType } from '../../utils/readingType';

// "Want to Read", or "Want to Listen" for an audiobook: the watchlist's name on a book or comic series.
export const wantedName = (type: string | undefined): string => (type === 'EBook' || type === 'Comic' ? 'Want to Read' : 'Want to Listen');

export const wantedLabel = (type: string | undefined, isWanted: boolean): string =>
    `${isWanted ? 'Remove from' : 'Add to'} ${wantedName(type)}`;

export const isReadingEntry = (item: WatchlistItem): boolean => isReadingType(item.type);
