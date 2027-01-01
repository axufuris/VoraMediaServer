import type { ComicReaderPage } from './comicPages';

export function madeUpPages(count: number, wide: number[] = []): ComicReaderPage[] {
    return Array.from({ length: count }, (_, index) => ({
        index,
        address: `/made-up/${index}.jpg`,
        thumbnailAddress: `/made-up/${index}-small.jpg`,
        width: wide.includes(index) ? 1600 : 800,
        height: 1200,
        isDoublePage: wide.includes(index),
    }));
}
