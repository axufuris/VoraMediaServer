import type { ComicReaderPage } from '../ComicReader/comicPages';
import { isKnown } from '../ComicReader/comicPages';
import { VIEWS, type ComicView } from '../ComicReader/comicReaderSettings';

export const STRIP_VIEWS_KEY = 'comic_strip_views';
const MOST_REMEMBERED = 500;
const STRIP_SHAPE = 3;

export function isStripComic(pages: ComicReaderPage[]): boolean {
    const known = pages.filter(isKnown);
    return known.filter(page => page.height >= page.width * STRIP_SHAPE).length * 2 > known.length;
}

function remembered(): [string, ComicView][] {
    try {
        const saved = JSON.parse(localStorage.getItem(STRIP_VIEWS_KEY) ?? '[]') as unknown;
        return Array.isArray(saved) ? saved.filter((entry): entry is [string, ComicView] => Array.isArray(entry) && VIEWS.includes(entry[1])) : [];
    } catch {
        return [];
    }
}

export function stripView(seriesId: string): ComicView {
    return remembered().find(([id]) => id === seriesId)?.[1] ?? 'webtoon';
}

export function rememberStripView(seriesId: string, view: ComicView) {
    const others = remembered().filter(([id]) => id !== seriesId);
    try {
        localStorage.setItem(STRIP_VIEWS_KEY, JSON.stringify([[seriesId, view], ...others].slice(0, MOST_REMEMBERED)));
    } catch { /* storage is full or blocked, so the choice lasts until the reader closes */ }
}
