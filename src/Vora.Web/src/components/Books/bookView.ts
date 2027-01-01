import type { BookFormat, BookSort, BookStatus } from '../../api/Books/bookService';

export interface BookView {
    sort: BookSort;
    descending: boolean;
    status: BookStatus | 'All';
}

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

export const DEFAULT_BOOK_VIEW: BookView = { sort: 'Title', descending: false, status: 'All' };

export const startsDescending = (sort: BookSort): boolean => sort === 'RecentlyAdded' || sort === 'RecentlyListened';

export function readBookView(saved: string | null): BookView {
    if (!saved) return DEFAULT_BOOK_VIEW;
    try {
        const view = JSON.parse(saved) as Partial<BookView> | null;
        return {
            sort: SORTS.find(option => option.value === view?.sort)?.value ?? DEFAULT_BOOK_VIEW.sort,
            descending: view?.descending === true,
            status: STATUSES.find(option => option.value === view?.status)?.value ?? DEFAULT_BOOK_VIEW.status,
        };
    } catch {
        return DEFAULT_BOOK_VIEW;
    }
}
