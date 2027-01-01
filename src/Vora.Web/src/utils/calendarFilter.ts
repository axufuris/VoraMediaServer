import type { CalendarEventVM } from '../api/Discovery/calendarService';
import { StorageKeys } from './storageKeys';

export const CalendarKinds = ['movies', 'shows', 'music', 'books', 'audiobooks', 'comics'] as const;
export type CalendarKind = (typeof CalendarKinds)[number];

export interface CalendarFilter {
    // No kind picked shows every kind.
    kinds: CalendarKind[];
    followedOnly: boolean;
}

const KIND_OF_TYPE: Record<string, CalendarKind> = {
    Movie: 'movies', Track: 'music', Album: 'music', EBook: 'books', Audiobook: 'audiobooks', Comic: 'comics',
};

export const kindOf = (ev: CalendarEventVM): CalendarKind => KIND_OF_TYPE[ev.mediaType] ?? 'shows';

export const passesFilter = (ev: CalendarEventVM, filter: CalendarFilter): boolean =>
    (filter.kinds.length === 0 || filter.kinds.includes(kindOf(ev))) && (!filter.followedOnly || ev.isFollowed === true);

export function readCalendarFilter(): CalendarFilter {
    try {
        const saved = JSON.parse(localStorage.getItem(StorageKeys.calendarFilter) ?? '{}') as Partial<CalendarFilter> | null;
        const kinds = Array.isArray(saved?.kinds) ? saved.kinds : [];
        return { kinds: CalendarKinds.filter(kind => kinds.includes(kind)), followedOnly: saved?.followedOnly === true };
    } catch {
        return { kinds: [], followedOnly: false };
    }
}

export const saveCalendarFilter = (filter: CalendarFilter) => localStorage.setItem(StorageKeys.calendarFilter, JSON.stringify(filter));
