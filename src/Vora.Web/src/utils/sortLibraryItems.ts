import type { LibraryItem } from '../api/Media/libraryService';
import type { SortDir, SortKey } from './librarySort';
import { recentlyAddedTime } from './recentlyAdded';

// String.localeCompare looks the collation up again on every call, which on a
// library of thousands is most of the sort. One collator gives the same order.
const collator = new Intl.Collator();

export const compareText = (a: string, b: string): number => collator.compare(a, b);

const RESOLUTION_ORDER = ['8K', '4320p', '4K', '2160p', '1440p', '1080p', '720p', '576p', '540p', '480p', 'SD', '360p', '240p'];

function resolutionRank(res: string | undefined): number {
    if (!res) return -1;
    const r = res.toUpperCase();
    for (let i = 0; i < RESOLUTION_ORDER.length; i++) {
        if (r.includes(RESOLUTION_ORDER[i].toUpperCase())) return RESOLUTION_ORDER.length - i;
    }
    return 0;
}

const KEY: Record<SortKey, (item: LibraryItem) => string | number> = {
    title: i => i.sortTitle || i.title,
    releaseDate: i => i.releaseDate || '',
    dateAdded: recentlyAddedTime,
    adminRating: i => i.serverAdminRating ?? -1,
    myRating: i => i.myRating ?? -1,
    criticRating: i => i.thirdPartyRating1 ?? -1,
    audienceRating: i => i.thirdPartyRating2 ?? -1,
    contentRating: i => i.contentRating || '',
    duration: i => i.durationSeconds ?? -1,
    resolution: i => resolutionRank(i.resolution),
};

// Sorts a copy. Each item's key is worked out once, and equal keys keep the
// order they came in.
export function sortLibraryItems(items: LibraryItem[], sortBy: SortKey, sortDir: SortDir): LibraryItem[] {
    const keyOf = KEY[sortBy];
    const direction = sortDir === 'asc' ? 1 : -1;
    return items
        .map(item => ({ item, key: keyOf(item) }))
        .sort((a, b) => direction * (typeof a.key === 'string' ? compareText(a.key, b.key as string) : a.key - (b.key as number)))
        .map(entry => entry.item);
}
