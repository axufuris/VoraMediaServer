import type { BookFormat, BookSort, BookStatus } from '../../api/Books/bookService';

export interface LibraryView<S extends string> {
    sort: S;
    descending: boolean;
    status: BookStatus | 'All' | 'Unmatched';
}

export type BookView = LibraryView<BookSort>;

export const SORTS: readonly { value: BookSort; label: string }[] = [
    { value: 'Title', label: 'Title' },
    { value: 'Author', label: 'Author' },
    { value: 'Series', label: 'Series' },
    { value: 'Released', label: 'Released' },
    { value: 'RecentlyAdded', label: 'Recently added' },
    { value: 'RecentlyListened', label: 'Recently listened' },
    { value: 'Length', label: 'Length' },
];

export const sortsFor = (format: BookFormat): readonly { value: BookSort; label: string }[] =>
    format === 'EBook'
        ? SORTS.filter(option => option.value !== 'Length').map(option => (option.value === 'RecentlyListened' ? { ...option, label: 'Recently read' } : option))
        : SORTS;

export const STATUSES: readonly { value: BookView['status']; label: string }[] = [
    { value: 'All', label: 'All' },
    { value: 'NotStarted', label: 'Not started' },
    { value: 'InProgress', label: 'In progress' },
    { value: 'Finished', label: 'Finished' },
];

const ADMIN_STATUSES: typeof STATUSES = [...STATUSES, { value: 'Unmatched', label: 'Not matched online' }];

export const statusesFor = (isAdmin: boolean): typeof STATUSES => (isAdmin ? ADMIN_STATUSES : STATUSES);

export const statusQuery = (status: LibraryView<string>['status']): { status?: BookStatus; unmatched?: boolean } =>
    status === 'All' ? {} : status === 'Unmatched' ? { unmatched: true } : { status };

export const startsDescending = (sort: BookSort): boolean => sort === 'RecentlyAdded' || sort === 'RecentlyListened';

export function readLibraryView<S extends string>(saved: string | null, sorts: readonly { value: S }[], isAdmin = false): LibraryView<S> {
    const first: LibraryView<S> = { sort: sorts[0].value, descending: false, status: 'All' };
    if (!saved) return first;
    try {
        const view = JSON.parse(saved) as Partial<LibraryView<S>> | null;
        return {
            sort: sorts.find(option => option.value === view?.sort)?.value ?? first.sort,
            descending: view?.descending === true,
            status: statusesFor(isAdmin).find(option => option.value === view?.status)?.value ?? first.status,
        };
    } catch {
        return first;
    }
}

export const readBookView = (saved: string | null, isAdmin = false): BookView => readLibraryView(saved, SORTS, isAdmin);
