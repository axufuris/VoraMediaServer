import { apiClient } from '../client';
import type { BookFormat } from './bookService';

export interface ReadingPeriod {
    year: number;
    month?: number | null;
    books: number;
    audiobooks: number;
    comics: number;
}

export interface ReadingCount {
    name: string;
    titles: number;
}

export interface FinishedTitle {
    id: string;
    mediaItemId: string;
    kind: BookFormat;
    title: string;
    authors?: string | null;
    coverUrl?: string | null;
    finishedAt: string;
}

export interface ReadingStats {
    year?: number | null;
    years: number[];
    books: number;
    audiobooks: number;
    comics: number;
    audiobookSeconds: number;
    pages: number;
    withoutDate: number;
    periods: ReadingPeriod[];
    authors: ReadingCount[];
    genres: ReadingCount[];
    comicSeries: ReadingCount[];
    totalTitles: number;
    titles: FinishedTitle[];
}

export const readingStatsService = {
    get: async (year: number | null, serverId?: string): Promise<ReadingStats> =>
        (await apiClient.get<ReadingStats>('/books/stats', {
            params: { year: year ?? undefined, timeZone: Intl.DateTimeFormat().resolvedOptions().timeZone },
            serverId,
        })).data,
};
