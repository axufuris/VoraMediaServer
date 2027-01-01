import type { ReadingLocator } from '../../reader/readingTypes';
import { savedPlace } from './readerNotes';

const PDF_TYPE = 'application/pdf';

const throughTo = (page: number, pages: number): number => (pages > 1 ? page / (pages - 1) : 1);

export const placeOfPage = (page: number, pages: number): ReadingLocator => ({
    href: 'book.pdf',
    type: PDF_TYPE,
    title: `Page ${page + 1}`,
    locations: { position: page + 1, totalProgression: throughTo(page, pages) },
});

export function pageOfPlace(locator: string | null | undefined): number | undefined {
    const place = savedPlace(locator);
    return place?.type === PDF_TYPE && place.locations.position !== undefined ? place.locations.position - 1 : undefined;
}

export const pageFor = (locator: string | null | undefined, progress: number, pages: number): number =>
    Math.min(Math.max(0, pages - 1), Math.max(0, pageOfPlace(locator) ?? Math.round(progress * (pages - 1))));
