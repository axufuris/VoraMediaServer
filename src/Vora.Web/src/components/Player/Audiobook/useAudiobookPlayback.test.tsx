import { act, renderHook, waitFor } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import type { BookDetails } from '../../../api/Books/bookService';
import type { PlayableMedia } from '../../../contexts/usePlayer';
import { audiobookSettingsStore } from '../../../utils/audiobookSettings';
import { BOOK_ERROR, useAudiobookPlayback } from './useAudiobookPlayback';

const mocks = vi.hoisted(() => ({
    getBook: vi.fn(),
    getStream: vi.fn(),
    report: vi.fn(),
    saveProgress: vi.fn(),
    saveProgressWhileLeaving: vi.fn(),
    playIfWanted: vi.fn(),
    cancelSleepTimer: vi.fn(),
    attachTimeline: vi.fn(),
    time: { currentTime: 0 },
    sleepTimer: { current: null as { kind: string } | null },
    videoRef: { current: null as HTMLVideoElement | null },
    hold: { release: vi.fn(), giveUp: vi.fn() },
}));

vi.mock('../../../api/Books/bookService', () => ({
    bookService: { getBook: mocks.getBook, getStream: mocks.getStream, saveProgress: mocks.saveProgress, saveProgressWhileLeaving: mocks.saveProgressWhileLeaving },
}));
vi.mock('../../../contexts/usePlaybackTransport', () => ({ usePlaybackTransportHost: () => ({ attachTimeline: mocks.attachTimeline }) }));
vi.mock('../../../api/Books/readingActivityService', () => ({ readingActivityService: { report: mocks.report } }));
vi.mock('./useVoiceProcessing', () => ({ useVoiceProcessing: () => undefined }));
vi.mock('../../../contexts/useSleepTimer', () => ({ useSleepTimer: () => ({ sleepTimer: mocks.sleepTimer.current, cancelSleepTimer: mocks.cancelSleepTimer }) }));
vi.mock('../../../contexts/usePlayer', () => {
    const seek = (seconds: number) => { if (mocks.videoRef.current) mocks.videoRef.current.currentTime = seconds; };
    const holdPlayWish = () => mocks.hold;
    return {
        usePlayer: () => ({ videoRef: mocks.videoRef, isPlaying: true, seek, playIfWanted: mocks.playIfWanted, holdPlayWish }),
        usePlayerTime: () => mocks.time,
    };
});

const details = (state: Partial<BookDetails['state']> = {}): BookDetails => ({
    id: 'book', libraryId: 'lib', format: 'Audiobook', title: 'Night Train', lengthSeconds: 1200, editions: 1, positionSeconds: 0, progress: 0,
    isFinished: false, addedAt: '2026-12-01T00:00:00Z', isAbridged: false, people: [], otherEditions: [],
    chapters: [
        { index: 0, title: 'One', startSeconds: 0, endSeconds: 300 },
        { index: 1, title: 'Two', startSeconds: 300, endSeconds: 1200 },
    ],
    state: { bookId: 'book', positionSeconds: 0, progress: 0, isFinished: false, timesFinished: 0, ...state },
});

const media: PlayableMedia = { id: 'book', title: 'Night Train', streamUrl: '', playbackContextType: 'Audiobook' };

let video: HTMLVideoElement;
const fire = (name: string) => act(() => { video.dispatchEvent(new Event(name)); });

const open = async (played: PlayableMedia = media) => {
    const view = renderHook(() => useAudiobookPlayback(played));
    await waitFor(() => expect(video.src).toContain('/stream'));
    fire('loadedmetadata');
    fire('playing');
    return view;
};
const at = (view: { rerender: () => void }, seconds: number) => {
    video.currentTime = seconds;
    fire('timeupdate');
    mocks.time = { currentTime: seconds };
    view.rerender();
};

beforeEach(() => {
    vi.clearAllMocks();
    localStorage.clear();
    audiobookSettingsStore.reload();
    video = document.createElement('video');
    Object.defineProperty(video, 'duration', { value: 1200, configurable: true });
    Object.defineProperty(video, 'readyState', { value: 4, configurable: true });
    video.load = vi.fn();
    video.pause = vi.fn();
    mocks.videoRef.current = video;
    mocks.time = { currentTime: 0 };
    mocks.sleepTimer.current = null;
    mocks.getBook.mockResolvedValue(details());
    mocks.getStream.mockResolvedValue({ url: 'http://server/stream', kind: 'File', contentType: 'audio/mp4', lengthSeconds: 1200, speed: 1, expiresAt: '' });
    mocks.saveProgress.mockResolvedValue({});
});

describe('useAudiobookPlayback', () => {
    describe('with a book in two files', () => {
        const openParts = async (positionSeconds: number) => {
            mocks.getBook.mockResolvedValue(details({ positionSeconds }));
            mocks.getStream.mockResolvedValue({ url: 'http://server/stream-1', kind: 'File', contentType: 'audio/mpeg', lengthSeconds: 1200, speed: 1, expiresAt: '', parts: [
                { url: 'http://server/stream-1', startSeconds: 0, durationSeconds: 300 },
                { url: 'http://server/stream-2', startSeconds: 300, durationSeconds: 900 },
            ] });
            return open();
        };

        it('opens the file the saved place is in, at that place', async () => {
            await openParts(500);

            expect(video.src).toContain('stream-2');
            expect(video.currentTime).toBe(200);
        });

        it('goes on with the next file at the end of the first, and saves places on the whole book', async () => {
            const view = await openParts(100);
            Object.defineProperty(video, 'ended', { value: true, configurable: true });
            fire('pause');
            fire('ended');
            Object.defineProperty(video, 'ended', { value: false, configurable: true });
            expect(video.src).toContain('stream-2');
            expect(view.result.current.hasEnded).toBe(false);

            fire('loadedmetadata');
            expect(mocks.playIfWanted).toHaveBeenCalledTimes(2);
            video.currentTime = 40;
            fire('timeupdate');
            fire('pause');
            expect(mocks.saveProgress).toHaveBeenLastCalledWith('book', 340, 1, undefined);
        });
    });

    it('goes on from the saved place at the saved speed, a little earlier after a long break', async () => {
        mocks.getBook.mockResolvedValue(details({ positionSeconds: 600, playbackSpeed: 1.5, lastListenedAt: '2020-01-01T00:00:00Z' }));

        await open();

        expect(video.currentTime).toBe(570);
        expect(video.playbackRate).toBe(1.5);
        expect(mocks.playIfWanted).toHaveBeenCalledWith(video);
    });

    it('starts a finished book from the beginning', async () => {
        mocks.getBook.mockResolvedValue(details({ positionSeconds: 1190, isFinished: true }));

        await open();

        expect(video.currentTime).toBe(0);
    });

    it('starts where it was told to, whatever was saved', async () => {
        mocks.getBook.mockResolvedValue(details({ positionSeconds: 600 }));

        await open({ ...media, startPosition: 300 });

        expect(video.currentTime).toBe(300);
    });

    describe('after a pause of an hour', () => {
        const pauseAt = async (seconds: number) => {
            const view = await open();
            at(view, seconds);
            vi.spyOn(Date, 'now').mockReturnValue(1_000_000);
            fire('pause');
            vi.spyOn(Date, 'now').mockReturnValue(1_000_000 + 3_600_000);
            return view;
        };
        afterEach(() => { vi.restoreAllMocks(); });

        it('goes back a little', async () => {
            await pauseAt(200);
            fire('play');
            expect(video.currentTime).toBe(180);
        });

        it('goes back also when the stream has to be opened again', async () => {
            await pauseAt(200);
            fire('play');
            fire('error');
            await waitFor(() => expect(mocks.getStream).toHaveBeenCalledTimes(2));
            video.currentTime = 0;
            fire('loadedmetadata');
            expect(video.currentTime).toBe(180);
        });

        it('stays at a place picked during the pause', async () => {
            await pauseAt(200);
            video.currentTime = 230;
            fire('seeked');
            fire('play');
            expect(video.currentTime).toBe(230);
        });

        it('stays when it is switched off', async () => {
            audiobookSettingsStore.set({ rewindAfterPause: false });
            await pauseAt(200);
            fire('play');
            expect(video.currentTime).toBe(200);
        });
    });

    it('saves the place when paused', async () => {
        const view = await open();
        at(view, 120);

        fire('pause');

        expect(mocks.saveProgress).toHaveBeenCalledWith('book', 120, 1, undefined);
    });

    it('saves nothing for a book that never began to play', async () => {
        const view = renderHook(() => useAudiobookPlayback(media));
        await waitFor(() => expect(video.src).toContain('/stream'));

        view.unmount();

        expect(mocks.saveProgress).not.toHaveBeenCalled();
    });

    it('goes to the next chapter, and back to the start of this one before the one before it', async () => {
        const view = await open();

        act(() => view.result.current.nextChapter());
        expect(video.currentTime).toBe(300);
        at(view, 340);
        act(() => view.result.current.previousChapter());
        expect(video.currentTime).toBe(300);
        at(view, 301);
        act(() => view.result.current.previousChapter());
        expect(video.currentTime).toBe(0);
    });

    it('stops at the end of the chapter when the sleep timer waits for it', async () => {
        mocks.sleepTimer.current = { kind: 'endOfTrack' };
        const view = await open();
        at(view, 299);

        at(view, 300.2);

        expect(video.pause).toHaveBeenCalled();
        expect(mocks.cancelSleepTimer).toHaveBeenCalled();
    });

    it('keeps playing when the listener jumps to another chapter with that timer on', async () => {
        mocks.sleepTimer.current = { kind: 'endOfTrack' };
        const view = await open();
        at(view, 100);

        act(() => view.result.current.nextChapter());
        at(view, 300);

        expect(video.pause).not.toHaveBeenCalled();
    });

    it('has ended once the last place is saved, until the listener goes back', async () => {
        const view = await open();
        at(view, 1200);
        Object.defineProperty(video, 'ended', { value: true, configurable: true });
        fire('ended');
        await waitFor(() => expect(view.result.current.hasEnded).toBe(true));
        expect(mocks.saveProgress).toHaveBeenCalledWith('book', 1200, 1, undefined);

        act(() => view.result.current.seekTo(600));
        expect(view.result.current.hasEnded).toBe(false);
    });

    it('asks for a new stream once when one breaks, then says the book cannot be played', async () => {
        const view = await open();

        fire('error');
        await waitFor(() => expect(mocks.getStream).toHaveBeenCalledTimes(2));
        expect(view.result.current.error).toBeNull();
        expect(mocks.report).not.toHaveBeenCalled();
        fire('error');

        await waitFor(() => expect(view.result.current.error).toBe(BOOK_ERROR));
        expect(mocks.report).toHaveBeenCalledExactlyOnceWith(expect.objectContaining({ kind: 'audio', itemId: 'book', position: '0 seconds' }), undefined);
        expect(mocks.hold.giveUp).toHaveBeenCalled();
    });
});
