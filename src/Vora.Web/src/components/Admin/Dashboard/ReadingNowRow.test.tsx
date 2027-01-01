import { render, screen } from '@testing-library/react';
import { describe, expect, it } from 'vitest';
import type { ReadingNow } from '../../../api/Books/readingActivityService';
import ReadingNowRow from './ReadingNowRow';

const row = (changes: Partial<ReadingNow> = {}): ReadingNow => ({
    itemId: 'b1', kind: 'EBook', title: 'Salt', detail: 'Ada Example', profileId: 'p1', userName: 'Sam', clientName: 'Vora for Android', deviceName: 'Tablet',
    progress: 0.42, isReadAlong: false, lastActiveAt: new Date().toISOString(), ...changes,
});
const textOf = (changes: Partial<ReadingNow>) => {
    const { container, unmount } = render(<ReadingNowRow row={row(changes)} />);
    const text = container.textContent;
    unmount();
    return text;
};

describe('ReadingNowRow', () => {
    it('says who reads what, where in it and on which device', () => {
        expect(textOf({ chapter: 'The Mine', page: 12 })).toBe('Salt · Ada ExampleSam·The Mine·Page 12·Tablet42%E-book');
        expect(textOf({ kind: 'Comic', page: 3, pageCount: 20, deviceName: null })).toContain('Sam·Page 3 of 20·Vora for Android');
    });

    it('shows the time and speed of an audiobook, and no note about turned pages', () => {
        const text = textOf({ kind: 'Audiobook', chapter: 'Chapter 2', positionSeconds: 3725, lengthSeconds: 36000, playbackSpeed: 1.25, lastActiveAt: '2020-01-01T00:00:00Z' });
        expect(text).toContain('Chapter 2·1.25×·Tablet1:02:05 / 10:00:00');
        expect(text).not.toContain('turned');
    });

    it('says how long ago a page was turned once it is more than a minute', () => {
        render(<ReadingNowRow row={row({ lastActiveAt: new Date(Date.now() - 190_000).toISOString() })} />);
        expect(screen.getByText('Last page turned 3 min ago')).toBeInTheDocument();
    });

    it('names the voice of a book read aloud, or its audiobook', () => {
        expect(textOf({ isReadAlong: true, voice: 'Iris' })).toContain('Read aloud by Iris');
        expect(textOf({ isReadAlong: true })).toContain('Read-along with the audiobook');
    });
});
