import { apiClient, sendWhileLeaving } from '../client';
import type { BookReadAlong } from './readAlongService';
import type { RemovedHistoryVM } from '../Media/historyService';
import { serverAddress } from '../../utils/serverAddress';

export type BookFormat = 'Audiobook' | 'EBook' | 'Comic';
export type BookStatus = 'NotStarted' | 'InProgress' | 'Finished';
export type BookSort = 'Title' | 'Author' | 'Series' | 'Released' | 'RecentlyAdded' | 'RecentlyListened' | 'Length';
export type BookRole = 'Author' | 'Narrator';
export type BookStreamQuality = 'high' | 'medium' | 'low';

export interface BookListItem {
    id: string;
    libraryId: string;
    format: BookFormat;
    title: string;
    subtitle?: string | null;
    coverUrl?: string | null;
    authors?: string | null;
    narrators?: string | null;
    seriesId?: string | null;
    seriesName?: string | null;
    seriesPosition?: number | null;
    year?: number | null;
    lengthSeconds: number;
    editions: number;
    positionSeconds: number;
    progress: number;
    isFinished: boolean;
    isProtected?: boolean;
    addedAt: string;
    hidesSpoilers?: boolean;
}

export interface BookUpNext {
    kind: 'None' | 'NextBook' | 'NextSeries';
    book?: BookListItem | null;
    seriesId?: string | null;
    seriesName?: string | null;
    hasMissingBooks: boolean;
    pageUrl?: string | null;
    credit?: CatalogCredit | null;
}

export interface BookPage {
    total: number;
    items: BookListItem[];
}

export interface BookPerson {
    id: string;
    name: string;
    imageUrl?: string | null;
    isAuthor: boolean;
    isNarrator: boolean;
    books: number;
}

export interface BookChapter {
    index: number;
    title: string;
    startSeconds: number;
    endSeconds: number;
}

export interface BookEdition {
    id: string;
    format: BookFormat;
    title: string;
    narrators?: string | null;
    coverUrl?: string | null;
    lengthSeconds: number;
    isAbridged: boolean;
    progress: number;
    lastListenedAt?: string | null;
    readAlong?: BookReadAlong | null;
}

export interface ReadingState {
    bookId: string;
    positionSeconds: number;
    progress: number;
    isFinished: boolean;
    timesFinished: number;
    playbackSpeed?: number | null;
    locator?: string | null;
    deviceName?: string | null;
    startedAt?: string | null;
    finishedAt?: string | null;
    lastListenedAt?: string | null;
}

export interface BookDetails extends BookListItem {
    overview?: string | null;
    publisher?: string | null;
    language?: string | null;
    isbn?: string | null;
    asin?: string | null;
    ageRating?: string | null;
    myRating?: number | null;
    serverAdminRating?: number | null;
    isAbridged: boolean;
    fileFormats?: string[];
    opensAsPages?: boolean;
    people: BookPerson[];
    chapters: BookChapter[];
    otherEditions: BookEdition[];
    state: ReadingState;
    genres?: string[];
    rating?: number | null;
    ratingSource?: string | null;
    credits?: CatalogCredit[];
}

export interface CatalogCredit {
    text: string;
    url: string;
}

export interface BookPersonDetails extends BookPerson {
    biography?: string | null;
    otherNames?: string[];
    credits?: CatalogCredit[];
}

export interface BookMatch {
    providerId: string;
    providerName: string;
    externalId: string;
    region?: string | null;
    title: string;
    subtitle?: string | null;
    authors?: string | null;
    narrators?: string | null;
    year?: number | null;
    lengthSeconds?: number | null;
    coverUrl?: string | null;
}

export interface BookMatches {
    title: string;
    author?: string | null;
    matches: BookMatch[];
    unavailable: string[];
}

export interface BookSeries {
    id: string;
    name: string;
    coverUrl?: string | null;
    authors?: string | null;
    books: number;
}

export interface Bookmark {
    id: string;
    positionSeconds: number;
    note?: string | null;
    chapterTitle?: string | null;
    createdAt: string;
}

export interface BookStream {
    url: string;
    kind: 'File' | 'Hls';
    contentType: string;
    lengthSeconds: number;
    speed: number;
    expiresAt: string;
    parts?: { url: string; startSeconds: number; durationSeconds: number }[];
}

export interface ReadingHistoryEntry {
    id: string;
    bookId: string;
    format?: BookFormat;
    title: string;
    authors?: string | null;
    coverUrl?: string | null;
    startedAt: string;
    lastListenedAt: string;
    finishedAt?: string | null;
    progress: number;
    deviceName?: string | null;
}

export interface ReadingHistoryPage {
    total: number;
    canRemove: boolean;
    items: ReadingHistoryEntry[];
}

export interface ContinueListeningBook {
    id: string;
    title: string;
    coverUrl?: string | null;
    authors?: string | null;
    narrators?: string | null;
    chapterTitle?: string | null;
    positionSeconds: number;
    lengthSeconds: number;
    secondsLeft: number;
    progress: number;
    lastListenedAt: string;
}

export interface ContinueReadingBook {
    id: string;
    title: string;
    coverUrl?: string | null;
    authors?: string | null;
    seriesName?: string | null;
    seriesPosition?: number | null;
    progress: number;
    lastReadAt: string;
}

export interface BookPageImage {
    index: number;
    width: number;
    height: number;
    isDoublePage: boolean;
    smallUrl: string;
    mediumUrl: string;
    largeUrl: string;
    zoomUrl: string;
}

export interface BookPages {
    bookId: string;
    fileId: string;
    startPage: number;
    expiresAt: string;
    pages: BookPageImage[];
    contents: { title: string; pageIndex: number; depth: number }[];
}

export interface EbookAddress {
    baseUrl: string;
    expiresAt: string;
}

export interface ReadingPlace {
    locator: string;
    progress: number;
    secondsAgo?: number;
}

export interface UnreadableFile {
    id: string;
    filePath: string;
    reason: string;
    sizeBytes: number;
    foundAt: string;
}

export interface BookQuery {
    libraryId?: string;
    format?: BookFormat;
    seriesId?: string;
    personId?: string;
    search?: string;
    status?: BookStatus;
    unmatched?: boolean;
    favorite?: boolean;
    sort?: BookSort;
    descending?: boolean;
    skip?: number;
    take?: number;
}

const PAGE_SIZE = 500;
const FIRST_OPENING_MS = 90_000;

const mark = (action: string) => async (bookId: string, serverId?: string): Promise<ReadingState> =>
    (await apiClient.post<ReadingState>(`/books/${bookId}/${action}`, undefined, { serverId })).data;

export const bookService = {
    getBooks: async (query: BookQuery, serverId?: string): Promise<BookPage> =>
        (await apiClient.get<BookPage>('/books', { params: { ...query }, serverId })).data,

    getAllBooks: async (query: BookQuery, serverId?: string): Promise<BookPage> => {
        const first = await bookService.getBooks({ ...query, skip: 0, take: PAGE_SIZE }, serverId);
        const items = [...first.items];
        while (items.length < first.total) {
            const next = await bookService.getBooks({ ...query, skip: items.length, take: PAGE_SIZE }, serverId);
            if (next.items.length === 0) break;
            items.push(...next.items);
        }
        return { total: items.length, items };
    },

    getBook: async (bookId: string, serverId?: string): Promise<BookDetails> =>
        (await apiClient.get<BookDetails>(`/books/${bookId}`, { serverId })).data,

    getUpNext: async (bookId: string, serverId?: string): Promise<BookUpNext> =>
        (await apiClient.get<BookUpNext>(`/books/${bookId}/up-next`, { serverId })).data,

    getSeries: async (libraryId: string, serverId?: string, favorite?: boolean): Promise<BookSeries[]> =>
        (await apiClient.get<BookSeries[]>('/books/series', { params: { libraryId, favorite }, serverId })).data,

    getPeople: async (libraryId: string, role: BookRole, serverId?: string, favorite?: boolean): Promise<BookPerson[]> =>
        (await apiClient.get<BookPerson[]>('/books/people', { params: { libraryId, role, favorite }, serverId })).data,

    getPerson: async (personId: string, serverId?: string): Promise<BookPersonDetails> =>
        (await apiClient.get<BookPersonDetails>(`/books/people/${personId}`, { serverId })).data,

    findMatches: async (bookId: string, title: string, author: string, serverId?: string): Promise<BookMatches> =>
        (await apiClient.get<BookMatches>(`/books/${bookId}/matches`, { params: { title: title || undefined, author: author || undefined }, serverId })).data,

    chooseMatch: async (bookId: string, match: BookMatch, serverId?: string): Promise<void> => {
        await apiClient.post(`/books/${bookId}/match`, { providerId: match.providerId, externalId: match.externalId, region: match.region }, { serverId });
    },

    refreshDetails: async (bookId: string, serverId?: string): Promise<void> => {
        await apiClient.post(`/books/${bookId}/refresh-details`, undefined, { serverId });
    },

    getStream: async (bookId: string, quality: BookStreamQuality | undefined, serverId?: string): Promise<BookStream> => {
        const { data } = await apiClient.get<BookStream>(`/books/${bookId}/stream-url`, { params: quality ? { quality } : {}, serverId });
        return { ...data, url: serverAddress(data.url, serverId) };
    },

    saveProgress: async (bookId: string, positionSeconds: number, playbackSpeed: number, serverId?: string): Promise<ReadingState> =>
        (await apiClient.post<ReadingState>(`/books/${bookId}/progress`, { positionSeconds, playbackSpeed }, { serverId })).data,

    saveProgressWhileLeaving: (bookId: string, positionSeconds: number, playbackSpeed: number, serverId?: string): void =>
        sendWhileLeaving('POST', `/books/${bookId}/progress`, { positionSeconds, playbackSpeed }, serverId),

    getEbookAddress: async (bookId: string, serverId?: string, audiobookId?: string, readAloud = false): Promise<EbookAddress> => {
        const { data } = await apiClient.get<EbookAddress>(`/books/${bookId}/read-url`, { params: { ...(audiobookId ? { audiobookId } : readAloud && { readAloud }) }, serverId, timeout: FIRST_OPENING_MS });
        return { ...data, baseUrl: serverAddress(data.baseUrl, serverId) };
    },

    getPages: async (bookId: string, serverId?: string): Promise<BookPages> => {
        const { data } = await apiClient.get<BookPages>(`/books/${bookId}/pages`, { serverId, timeout: FIRST_OPENING_MS });
        return {
            ...data,
            pages: data.pages.map(page => ({
                ...page,
                smallUrl: serverAddress(page.smallUrl, serverId),
                mediumUrl: serverAddress(page.mediumUrl, serverId),
                largeUrl: serverAddress(page.largeUrl, serverId),
                zoomUrl: serverAddress(page.zoomUrl, serverId),
            })),
        };
    },

    getState: async (bookId: string, serverId?: string): Promise<ReadingState> =>
        (await apiClient.get<ReadingState>(`/books/${bookId}/state`, { serverId })).data,

    savePlace: async (bookId: string, place: ReadingPlace, serverId?: string): Promise<ReadingState> =>
        (await apiClient.post<ReadingState>(`/books/${bookId}/progress`, place, { serverId })).data,

    savePlaceWhileLeaving: (bookId: string, place: ReadingPlace, serverId?: string): void =>
        sendWhileLeaving('POST', `/books/${bookId}/progress`, place, serverId),

    getUnreadableFiles: async (libraryId: string, serverId?: string): Promise<UnreadableFile[]> =>
        (await apiClient.get<UnreadableFile[]>('/books/unreadable-files', { params: { libraryId }, serverId })).data,

    markSeries: async (seriesId: string, finished: boolean, which: { format?: BookFormat; throughBookId?: string }, serverId?: string): Promise<void> => {
        await apiClient.post(`/books/series/${seriesId}/finished`, { finished, ...which }, { serverId });
    },

    markFinished: mark('finished'),
    markUnfinished: mark('unfinished'),
    startOver: mark('start-over'),
    hideFromContinueListening: mark('hide-from-continue-listening'),

    getBookmarks: async (bookId: string, serverId?: string): Promise<Bookmark[]> =>
        (await apiClient.get<Bookmark[]>(`/books/${bookId}/bookmarks`, { serverId })).data,

    addBookmark: async (bookId: string, positionSeconds: number, note: string | null, serverId?: string): Promise<void> => {
        await apiClient.post(`/books/${bookId}/bookmarks`, { positionSeconds, note }, { serverId });
    },

    editBookmark: async (bookId: string, bookmarkId: string, note: string | null, serverId?: string): Promise<void> => {
        await apiClient.put(`/books/${bookId}/bookmarks/${bookmarkId}`, { note }, { serverId });
    },

    deleteBookmark: async (bookId: string, bookmarkId: string, serverId?: string): Promise<void> => {
        await apiClient.delete(`/books/${bookId}/bookmarks/${bookmarkId}`, { serverId });
    },

    getHistory: async (format: BookFormat, skip: number, take: number, serverId?: string): Promise<ReadingHistoryPage> =>
        (await apiClient.get<ReadingHistoryPage>('/books/history', { params: { format, skip, take }, serverId })).data,

    removeHistory: async (ids: string[], serverId?: string): Promise<RemovedHistoryVM> => {
        const { data } = await apiClient.post<{ removed: number }>('/books/history/remove', { ids }, { serverId });
        return { removed: data.removed, stillPlaying: 0 };
    },
};
