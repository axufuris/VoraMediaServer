import type { ReadingPeriod } from '../../api/Books/readingStatsService';

const count = (titles: number, one: string, many: string): string => `${titles.toLocaleString()} ${titles === 1 ? one : many}`;

const monthOf = (period: ReadingPeriod, month: 'narrow' | 'short' | 'long'): string =>
    new Date(period.year, (period.month ?? 1) - 1, 1).toLocaleDateString(undefined, { month });

export const periodTotal = (period: ReadingPeriod): number => period.books + period.audiobooks + period.comics;

export const periodLabel = (period: ReadingPeriod): string => (period.month ? monthOf(period, 'short') : String(period.year));

export const periodLetter = (period: ReadingPeriod): string => (period.month ? monthOf(period, 'narrow') : String(period.year));

export const periodName = (period: ReadingPeriod): string => (period.month ? `${monthOf(period, 'long')} ${period.year}` : String(period.year));

export function describePeriod(period: ReadingPeriod): string {
    const parts = [
        period.books > 0 ? count(period.books, 'book', 'books') : null,
        period.audiobooks > 0 ? count(period.audiobooks, 'audiobook', 'audiobooks') : null,
        period.comics > 0 ? count(period.comics, 'comic', 'comics') : null,
    ].filter(part => part !== null);
    return parts.length === 0 ? 'nothing finished' : parts.join(', ');
}

export function listeningHours(seconds: number): string {
    const hours = seconds / 3600;
    return hours >= 10 ? Math.round(hours).toLocaleString() : (Math.round(hours * 10) / 10).toLocaleString();
}
