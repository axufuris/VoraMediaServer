import { beforeEach, describe, expect, it } from 'vitest';
import { BookParts } from './bookParts';

const set = (element: HTMLMediaElement, name: 'duration' | 'ended', value: number | boolean) => Object.defineProperty(element, name, { value, configurable: true });

describe('BookParts', () => {
    let element: HTMLMediaElement;
    let parts: BookParts;

    beforeEach(() => {
        element = document.createElement('audio');
        set(element, 'duration', 100);
        parts = new BookParts(element, [
            { url: 'http://here/one', startSeconds: 0, durationSeconds: 100 },
            { url: 'http://here/two', startSeconds: 100, durationSeconds: 50 },
        ], 150);
        parts.seek(20);
        parts.settle();
    });

    it('moves inside a file without loading it again', () => {
        parts.seek(60);

        expect(element.src).toBe('http://here/one');
        expect(element.currentTime).toBe(60);
        expect(parts.isBetweenParts).toBe(false);
    });

    it('loads the file a place is in, and answers that place while it loads', () => {
        parts.seek(130);

        expect(element.src).toBe('http://here/two');
        expect(parts.isBetweenParts).toBe(true);
        expect(parts.position).toBe(130);

        set(element, 'duration', 50);
        parts.settle();
        expect(element.currentTime).toBe(30);
        expect(parts.isBetweenParts).toBe(false);
    });

    it('keeps the last place asked for while a file loads', () => {
        parts.seek(130);
        parts.seek(110);
        parts.settle();

        expect(element.currentTime).toBe(10);
    });

    it('knows the end of a file from the end of the book', () => {
        set(element, 'ended', true);
        expect(parts.isBetweenParts).toBe(true);
        expect(parts.next()).toBe(100);
        element.currentTime = 0;
        parts.settle();

        expect(parts.isBetweenParts).toBe(false);
        expect(parts.next()).toBeNull();
    });
});
