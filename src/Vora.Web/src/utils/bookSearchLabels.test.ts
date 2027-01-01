import { describe, expect, it } from 'vitest';
import { bookPersonPath, bookSearchLines, comicSearchLines } from './bookSearchLabels';

const book = { authors: 'Ada Salt', seriesName: 'Tideline', seriesPosition: 2, lengthSeconds: 7200 };

describe('book search labels', () => {
    it('shows the series under an e-book and the length under an audiobook', () => {
        expect(bookSearchLines({ ...book, format: 'EBook' })).toEqual(['Ada Salt', 'Tideline #2']);
        expect(bookSearchLines({ ...book, format: 'EBook', seriesPosition: null })).toEqual(['Ada Salt', 'Tideline']);
        expect(bookSearchLines({ ...book, format: 'Audiobook' })).toEqual(['Ada Salt', '2 hr']);
        expect(bookSearchLines({ format: 'EBook', lengthSeconds: 0 })).toEqual([]);
    });

    it('shows the size of a comic series and the story of an issue', () => {
        expect(comicSearchLines({ kind: 'Series', year: 2016, issues: 42 })).toEqual(['2016 · 42 issues']);
        expect(comicSearchLines({ kind: 'Series', issues: 0 })).toEqual([]);
        expect(comicSearchLines({ kind: 'Issue', storyTitle: 'High Tide', year: 2016, issues: 0 })).toEqual(['High Tide']);
        expect(comicSearchLines({ kind: 'Issue', year: 2016, issues: 0 })).toEqual(['2016']);
    });

    it('opens a person in the library that holds their books', () => {
        expect(bookPersonPath({ id: 'p1', name: 'Ada & Co', libraryId: 'l1', serverId: 's1' })).toBe('/server/s1/library/l1?person=p1&name=Ada+%26+Co');
    });
});
