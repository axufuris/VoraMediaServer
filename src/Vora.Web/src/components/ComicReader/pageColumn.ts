import type { PageSize } from './comicPages';

const WIDEST_COLUMN = 800;
export const READING_LINE = 0.35;

export interface ColumnPlace {
    page: number;
    share: number;
}

export function columnWidth(view: number, zoom: number): number {
    return Math.min(view, WIDEST_COLUMN) * zoom;
}

export function pageTops(sizes: PageSize[], width: number): number[] {
    const tops = [0];
    for (const size of sizes) tops.push(tops[tops.length - 1] + width * size.height / size.width);
    return tops;
}

export function pageAt(tops: number[], position: number): number {
    const last = tops.length - 2;
    const at = tops.findIndex((_, i) => i <= last && position < tops[i + 1]);
    return at === -1 ? last : at;
}

export function placeAt(tops: number[], position: number): ColumnPlace {
    const page = pageAt(tops, position);
    const height = tops[page + 1] - tops[page];
    return { page, share: height > 0 ? (position - tops[page]) / height : 0 };
}

export function positionOf(tops: number[], place: ColumnPlace): number {
    return tops[place.page] + place.share * (tops[place.page + 1] - tops[place.page]);
}

export function pagesInView(tops: number[], scroll: number, view: number): [number, number] {
    return [pageAt(tops, scroll), pageAt(tops, scroll + view)];
}

export function readingPage(tops: number[], scroll: number, view: number): number {
    return pagesSeen(tops, scroll, view) === tops.length - 1 ? tops.length - 2 : pageAt(tops, scroll + view * READING_LINE);
}

export function pagesSeen(tops: number[], scroll: number, view: number): number {
    return tops.slice(1).filter(bottom => bottom <= scroll + view + 2).length;
}
