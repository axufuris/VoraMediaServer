import { beforeEach, expect, it } from 'vitest';
import { madeUpPages } from '../ComicReader/madeUpPages';
import { isStripComic, rememberStripView, STRIP_VIEWS_KEY, stripView } from './stripViews';

const sized = (...sizes: [number, number][]) => madeUpPages(sizes.length).map((page, at) => ({ ...page, width: sizes[at][0], height: sizes[at][1] }));

beforeEach(() => localStorage.clear());

it('knows a comic of tall strips by most of its pages', () => {
    expect(isStripComic(sized([800, 1200], [800, 9000], [800, 2400]))).toBe(true);
    expect(isStripComic(sized([800, 1200], [800, 9000]))).toBe(false);
    expect(isStripComic(sized([800, 1200], [800, 1200], [800, 9000]))).toBe(false);
});

it('leaves out pages without a known size', () => {
    expect(isStripComic(sized([0, 0], [0, 0], [800, 9000]))).toBe(true);
    expect(isStripComic(sized([0, 0]))).toBe(false);
    expect(isStripComic([])).toBe(false);
});

it('scrolls until another view was picked for that series', () => {
    rememberStripView('a', 'single');
    expect(stripView('a')).toBe('single');
    expect(stripView('b')).toBe('webtoon');
    rememberStripView('a', 'webtoon');
    expect(stripView('a')).toBe('webtoon');
});

it('starts again from a broken note', () => {
    for (const broken of ['{', 'null', '3', '[null,["a","cube"]]']) {
        localStorage.setItem(STRIP_VIEWS_KEY, broken);
        expect(stripView('a')).toBe('webtoon');
    }
});
