import { act, renderHook, waitFor } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { useNextBook } from './useNextBook';

const mocks = vi.hoisted(() => ({ getUpNext: vi.fn(), getMyReadingPreferences: vi.fn(), playMedia: vi.fn(), setMinimized: vi.fn(), queue: [] as { id: string; playbackContextType: string }[] }));

vi.mock('../../../api/Books/bookService', () => ({ bookService: { getUpNext: mocks.getUpNext } }));
vi.mock('../../../api/Users/profileService', () => ({ profileService: { getMyReadingPreferences: mocks.getMyReadingPreferences } }));
vi.mock('../../../contexts/usePlayer', () => ({ usePlayer: () => ({ playMedia: mocks.playMedia, setMinimized: mocks.setMinimized, isMinimized: true, queue: mocks.queue, queueIndex: 0 }) }));

const next = { id: 'b2', format: 'Audiobook', title: 'Day Train', lengthSeconds: 600, positionSeconds: 0, progress: 0, isFinished: false };
const open = (stopsHere = false) => renderHook(() => useNextBook({ bookId: 'b1', hasEnded: true, stopsHere }));
const pass = (ms: number) => act(async () => { await vi.advanceTimersByTimeAsync(ms); });

beforeEach(() => {
    vi.resetAllMocks();
    mocks.queue = [];
    vi.useFakeTimers({ shouldAdvanceTime: true });
    mocks.getUpNext.mockResolvedValue({ kind: 'NextBook', hasMissingBooks: false, book: next });
    mocks.getMyReadingPreferences.mockResolvedValue({ autoPlayNextBook: true });
});

afterEach(() => { vi.useRealTimers(); });

describe('useNextBook', () => {
    it('starts the next book after ten seconds, and keeps the player small', async () => {
        const view = open();
        await waitFor(() => expect(view.result.current.secondsLeft).toBe(10));
        await pass(9_000);
        expect(mocks.playMedia).not.toHaveBeenCalled();
        await pass(1_500);
        expect(mocks.playMedia).toHaveBeenCalledTimes(1);
        expect(mocks.playMedia.mock.calls[0][0]).toMatchObject({ id: 'b2' });
        expect(mocks.setMinimized).toHaveBeenCalledWith(true);
    });

    it('leaves the next book to a playlist that goes on', async () => {
        mocks.queue = ['b1', 'b7'].map(id => ({ id, playbackContextType: 'Audiobook' }));
        open();
        await pass(15_000);
        expect(mocks.getUpNext).not.toHaveBeenCalled();
        expect(mocks.playMedia).not.toHaveBeenCalled();
    });

    it('stays when the listener cancels', async () => {
        const view = open();
        await waitFor(() => expect(view.result.current.secondsLeft).toBe(10));
        act(() => view.result.current.cancel());
        await pass(15_000);
        expect(view.result.current.secondsLeft).toBeNull();
        expect(mocks.playMedia).not.toHaveBeenCalled();
    });

    it('only offers the next book with the setting off, after a sleep timer, or for a new series', async () => {
        mocks.getMyReadingPreferences.mockResolvedValue({ autoPlayNextBook: false });
        const off = open();
        await waitFor(() => expect(off.result.current.upNext?.book?.id).toBe('b2'));
        await pass(15_000);

        mocks.getMyReadingPreferences.mockResolvedValue({ autoPlayNextBook: true });
        open(true);
        await pass(15_000);

        mocks.getUpNext.mockResolvedValue({ kind: 'NextSeries', hasMissingBooks: false, book: next });
        open();
        await pass(15_000);
        expect(mocks.playMedia).not.toHaveBeenCalled();
    });
});
