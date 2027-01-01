import type { ReadingType } from '../api/Discovery/readingRequestService';

export type DiscoverSection = 'Screen' | ReadingType;

export const READING_TYPES: readonly ReadingType[] = ['EBook', 'Audiobook', 'Comic'];

export const SECTION_NAMES: Record<DiscoverSection, string> = {
    Screen: 'Movies & Shows',
    EBook: 'Books',
    Audiobook: 'Audiobooks',
    Comic: 'Comics',
};

export const isReadingType = (type: string | null | undefined): type is ReadingType => READING_TYPES.some(known => known === type);

export const sectionOf = (row: { section?: string }): DiscoverSection => (isReadingType(row.section) ? row.section : 'Screen');
