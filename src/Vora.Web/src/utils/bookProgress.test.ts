import { describe, expect, it } from 'vitest';
import type { BookChapter } from '../api/Books/bookService';
import { bookProgressPercent, chapterAt, clampSpeed, formatLength, startLabel, resumeAfterPause, rewindAfterPause, speedLabel } from './bookProgress';

const MINUTE = 60_000;
const chapters: BookChapter[] = [
    { index: 0, title: 'One', startSeconds: 0, endSeconds: 300 },
    { index: 1, title: 'Two', startSeconds: 300, endSeconds: 900 },
    { index: 2, title: 'Three', startSeconds: 900, endSeconds: 1200 },
];

describe('bookProgress', () => {
    it('names the button after how far the listener is', () => {
        expect(startLabel({ positionSeconds: 0, isFinished: false })).toBe('Listen');
        expect(startLabel({ positionSeconds: 90, isFinished: false })).toBe('Continue');
        expect(startLabel({ positionSeconds: 90, isFinished: true })).toBe('Listen again');
    });

    it('names the button for an e-book in reading words, from the progress alone', () => {
        expect(startLabel({ format: 'EBook', positionSeconds: 0, progress: 0, isFinished: false })).toBe('Read');
        expect(startLabel({ format: 'EBook', positionSeconds: 0, progress: 0.2, isFinished: false })).toBe('Continue reading');
        expect(startLabel({ format: 'EBook', positionSeconds: 0, progress: 1, isFinished: true })).toBe('Read again');
    });

    it('draws a progress bar only for a book part way through, never too thin to see', () => {
        expect(bookProgressPercent({ progress: 0, positionSeconds: 0, isFinished: false })).toBeUndefined();
        expect(bookProgressPercent({ progress: 1, positionSeconds: 1200, isFinished: true })).toBeUndefined();
        expect(bookProgressPercent({ progress: 0.001, positionSeconds: 31, isFinished: false })).toBe(1);
        expect(bookProgressPercent({ progress: 0.5, positionSeconds: 600, isFinished: false })).toBe(50);
    });

    it('writes lengths in hours and minutes', () => {
        expect(formatLength(20)).toBe('under 1 min');
        expect(formatLength(1200)).toBe('20 min');
        expect(formatLength(3600)).toBe('1 hr');
        expect(formatLength(3600 * 11 + 125)).toBe('11 hr 2 min');
    });

    it('finds the chapter a place is in', () => {
        expect(chapterAt(chapters, 0)?.title).toBe('One');
        expect(chapterAt(chapters, 300)?.title).toBe('Two');
        expect(chapterAt(chapters, 5000)?.title).toBe('Three');
        expect(chapterAt([], 10)).toBeUndefined();
    });

    it('goes back further the longer the pause was', () => {
        expect([5_000, MINUTE, 30 * MINUTE, 300 * MINUTE, 3000 * MINUTE].map(rewindAfterPause)).toEqual([0, 3, 10, 20, 30]);
    });

    it('never goes back past the start of the chapter', () => {
        expect(resumeAfterPause(600, 30 * MINUTE, chapters)).toBe(590);
        expect(resumeAfterPause(304, 30 * MINUTE, chapters)).toBe(300);
        expect(resumeAfterPause(4, 30 * MINUTE, [])).toBe(0);
    });

    it('keeps a speed within what the server takes', () => {
        expect([0.1, 1.234, 9, Number.NaN].map(clampSpeed)).toEqual([0.5, 1.23, 3, 1]);
        expect(speedLabel(1.5)).toBe('1.5×');
    });
});
