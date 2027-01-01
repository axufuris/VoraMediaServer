import { describe, expect, it } from 'vitest';
import type { ReadingState } from '../api/Books/bookService';
import type { ComicReadingState } from '../api/Comics/comicService';
import { afterAudiobookPlace, afterComicPlace, afterEbookPlace, afterFinished, afterUnfinished, afterVideoPlace } from './readingRules';

const NOW = '2027-01-01T12:00:00Z';
const book: ReadingState = { bookId: 'b', positionSeconds: 0, progress: 0, isFinished: false, timesFinished: 0 };
const comic: ComicReadingState = { issueId: 'c', pageIndex: 0, progress: 0, isFinished: false, timesFinished: 0 };

describe('the places saved without the server', () => {
    it('leaves an e-book alone when it was only opened', () => {
        expect(afterEbookPlace(book, { locator: '{}', progress: 0.0005 }, NOW)).toBeNull();
    });

    it('finishes an e-book near its end, and counts it once', () => {
        const done = afterEbookPlace(book, { locator: '{}', progress: 0.98 }, NOW);
        expect(done).toMatchObject({ isFinished: true, timesFinished: 1, finishedAt: NOW });
        expect(done && afterEbookPlace(done, { locator: '{}', progress: 0.99 }, NOW)).toMatchObject({ isFinished: true, timesFinished: 1 });
    });

    it('keeps a finished e-book finished until it is really read again', () => {
        const done = afterFinished(book, NOW);
        expect(afterEbookPlace(done, { locator: '{}', progress: 0.01 }, NOW)).toBeNull();
        expect(afterEbookPlace({ ...done, startedAt: '2026-12-01T12:00:00Z' }, { locator: '{}', progress: 0.1 }, NOW))
            .toMatchObject({ isFinished: false, timesFinished: 1, startedAt: '2026-12-01T12:00:00Z' });
    });

    it('finishes an audiobook half a minute before its end', () => {
        expect(afterAudiobookPlace(book, 1000, [], { positionSeconds: 960, playbackSpeed: 1 }, NOW)?.isFinished).toBe(false);
        expect(afterAudiobookPlace(book, 1000, [], { positionSeconds: 970, playbackSpeed: 1.5 }, NOW)).toMatchObject({ isFinished: true, progress: 0.97, playbackSpeed: 1.5 });
    });

    it('finishes an audiobook where its closing credits start', () => {
        const chapters = [{ index: 0, title: 'One', startSeconds: 0, endSeconds: 900 }, { index: 1, title: 'Closing Credits', startSeconds: 900, endSeconds: 1000 }];
        expect(afterAudiobookPlace(book, 1000, chapters, { positionSeconds: 899, playbackSpeed: 1 }, NOW)?.isFinished).toBe(false);
        expect(afterAudiobookPlace(book, 1000, chapters, { positionSeconds: 900, playbackSpeed: 1 }, NOW)?.isFinished).toBe(true);
    });

    it('leaves an audiobook alone in its first half minute when it is finished or was never heard', () => {
        const start = { positionSeconds: 20, playbackSpeed: 1 };
        expect(afterAudiobookPlace(book, 1000, [], start, NOW)).toBeNull();
        expect(afterAudiobookPlace({ ...book, lastListenedAt: NOW, isFinished: true }, 1000, [], start, NOW)).toBeNull();
        expect(afterAudiobookPlace({ ...book, lastListenedAt: NOW }, 1000, [], start, NOW)).toMatchObject({ positionSeconds: 20 });
    });

    it('finishes a comic on its last page, and does not reopen a finished one for a look', () => {
        const done = afterComicPlace(comic, 20, 19, NOW);
        expect(done).toMatchObject({ isFinished: true, progress: 1 });
        expect(done && afterComicPlace(done, 20, 0, NOW)).toBeNull();
        expect(done && afterComicPlace(done, 20, 15, NOW)).toBeNull();
        expect(done && afterComicPlace(done, 20, 3, NOW)).toMatchObject({ isFinished: false, pageIndex: 3 });
    });

    it('keeps the place in a book through finished and unfinished, and puts a comic back on its first page', () => {
        const reading = { ...book, progress: 0.5, positionSeconds: 400, locator: '{}' };
        const done = afterFinished(reading, NOW);
        expect(done).toMatchObject({ isFinished: true, timesFinished: 1, progress: 0.5, positionSeconds: 400, locator: '{}' });
        expect(afterUnfinished(done)).toMatchObject({ isFinished: false, finishedAt: null, progress: 0.5, positionSeconds: 400, locator: '{}' });
        expect(afterUnfinished(afterFinished({ ...comic, pageIndex: 9, progress: 0.5 }, NOW))).toMatchObject({ isFinished: false, progress: 0, pageIndex: 0 });
    });

    it('saves the first page or second of a title that was started over only for an audiobook', () => {
        const before = { lastListenedAt: NOW, lastReadAt: NOW, timesFinished: 1 };
        expect(afterEbookPlace({ ...book, ...before }, { locator: '{}', progress: 0 }, NOW)).toBeNull();
        expect(afterComicPlace({ ...comic, ...before }, 10, 0, NOW)).toBeNull();
        expect(afterAudiobookPlace({ ...book, ...before }, 1000, [], { positionSeconds: 1, playbackSpeed: 1 }, NOW)).toMatchObject({ positionSeconds: 1 });
        expect(afterComicPlace({ ...comic, pageIndex: 4, progress: 0.5 }, 10, 0, NOW)).toMatchObject({ pageIndex: 0 });
    });

    it('keeps the place in a video as the server does', () => {
        const video = { episodeId: 'e', positionSeconds: 0, progress: 0, isFinished: false, timesFinished: 0 };
        expect(afterVideoPlace(video, 1000, 20, NOW)).toMatchObject({ positionSeconds: 0, progress: 0, isFinished: false });
        expect(afterVideoPlace(video, 1000, 300, NOW)).toMatchObject({ positionSeconds: 300, progress: 0.3, isFinished: false });
        const watched = afterVideoPlace(video, 1000, 900, NOW);
        expect(watched).toMatchObject({ positionSeconds: 0, progress: 1, isFinished: true, timesFinished: 1 });
        expect(afterVideoPlace(watched, 1000, 10, NOW)).toMatchObject({ isFinished: true, timesFinished: 1 });
        expect(afterVideoPlace(watched, 1000, 300, NOW)).toMatchObject({ isFinished: false, positionSeconds: 300 });
    });
});
