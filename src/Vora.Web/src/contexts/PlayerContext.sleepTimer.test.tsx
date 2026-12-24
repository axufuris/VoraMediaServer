import { afterEach, beforeEach, describe, it, expect, vi } from 'vitest';
import { act, renderHook } from '@testing-library/react';
import type { ReactNode } from 'react';
import { PlayerProvider } from './PlayerContext';
import { usePlayer, type PlayableMedia } from './usePlayer';
import { SLEEP_TIMER_RETRY_MS, useSleepTimer } from './useSleepTimer';

const resolved = () => Promise.resolve(undefined);

vi.mock('../api/Music/musicService', () => ({
    musicService: new Proxy({}, {
        get: (_target, prop) => prop === 'resolveTrackStream'
            ? () => Promise.resolve({ url: 'https://example.test/track.mp3', quality: null })
            : resolved,
    }),
}));

vi.mock('../api/Streaming/streamingService', () => ({
    streamingService: new Proxy({}, { get: () => resolved }),
}));

vi.mock('../hooks/useSignalREvent', () => ({ useSignalREvent: () => { } }));

vi.mock('../dialogs', () => ({
    useDialog: () => ({ alert: resolved, confirm: () => Promise.resolve(true), prompt: () => Promise.resolve(null) }),
}));

const MINUTE = 60_000;

const wrapper = ({ children }: { children: ReactNode }) => <PlayerProvider>{children}</PlayerProvider>;
const track = (id: string): PlayableMedia => ({ id, title: `Track ${id}`, streamUrl: '', playbackContextType: 'Music' });
const film: PlayableMedia = { id: 'film', title: 'Film', streamUrl: 'https://example.test/film.m3u8', sessionId: 'session' };

let paused = false;

const playTwoSongs = async () => {
    const { result } = renderHook(() => ({ player: usePlayer(), sleep: useSleepTimer() }), { wrapper });
    const video = document.createElement('video');
    result.current.player.videoRef.current = video;
    await act(async () => result.current.player.playQueue([track('1'), track('2')], 0));
    act(() => { video.dispatchEvent(new Event('play')); });
    return { result, video };
};

beforeEach(() => {
    vi.useFakeTimers();
    paused = false;
    vi.spyOn(HTMLMediaElement.prototype, 'load').mockImplementation(() => { });
    vi.spyOn(HTMLMediaElement.prototype, 'play').mockImplementation(() => Promise.resolve());
    vi.spyOn(HTMLMediaElement.prototype, 'paused', 'get').mockImplementation(() => paused);
    vi.spyOn(HTMLMediaElement.prototype, 'pause').mockImplementation(function (this: HTMLMediaElement) {
        paused = true;
        this.dispatchEvent(new Event('pause'));
    });
});

afterEach(() => {
    vi.useRealTimers();
    vi.restoreAllMocks();
});

describe('the sleep timer', () => {
    it('pauses the music when the time is up and keeps the queue', async () => {
        const { result } = await playTwoSongs();
        act(() => result.current.sleep.startSleepTimer(5));

        act(() => { vi.advanceTimersByTime(5 * MINUTE - 1); });
        expect(result.current.player.isPlaying).toBe(true);

        act(() => { vi.advanceTimersByTime(1); });
        expect(result.current.player.isPlaying).toBe(false);
        expect(result.current.player.queue).toHaveLength(2);
        expect(result.current.player.currentMedia?.id).toBe('1');
        expect(result.current.sleep.sleepTimer).toBeNull();
    });

    it('keeps counting across songs and starts over when another time is picked', async () => {
        const { result } = await playTwoSongs();
        act(() => result.current.sleep.startSleepTimer(5));
        act(() => { vi.advanceTimersByTime(4 * MINUTE); });
        await act(async () => result.current.player.nextTrack());
        act(() => result.current.sleep.startSleepTimer(15));

        act(() => { vi.advanceTimersByTime(14 * MINUTE); });
        expect(result.current.player.isPlaying).toBe(true);
        act(() => { vi.advanceTimersByTime(MINUTE); });
        expect(result.current.player.isPlaying).toBe(false);
    });

    it('waits for the next song to start when the time is up between two songs', async () => {
        const { result } = await playTwoSongs();
        act(() => result.current.sleep.startSleepTimer(5));
        paused = true;
        act(() => { vi.advanceTimersByTime(5 * MINUTE); });
        expect(result.current.sleep.sleepTimer).not.toBeNull();

        paused = false;
        act(() => { vi.advanceTimersByTime(SLEEP_TIMER_RETRY_MS); });
        expect(result.current.player.isPlaying).toBe(false);
        expect(result.current.sleep.sleepTimer).toBeNull();
    });

    it('does nothing once it is turned off', async () => {
        const { result } = await playTwoSongs();
        act(() => result.current.sleep.startSleepTimer(5));
        act(() => result.current.sleep.cancelSleepTimer());

        act(() => { vi.advanceTimersByTime(10 * MINUTE); });
        expect(result.current.player.isPlaying).toBe(true);
    });

    it('stops at the end of the current track once, then plays on as usual', async () => {
        const { result, video } = await playTwoSongs();
        act(() => result.current.sleep.startSleepTimer('endOfTrack'));

        await act(async () => { video.dispatchEvent(new Event('ended')); });
        expect(result.current.player.currentMedia?.id).toBe('1');
        expect(result.current.player.isPlaying).toBe(false);
        expect(result.current.sleep.sleepTimer).toBeNull();

        await act(async () => { video.dispatchEvent(new Event('ended')); });
        expect(result.current.player.currentMedia?.id).toBe('2');
    });

    it('is dropped when the player closes or a film starts', async () => {
        const { result } = await playTwoSongs();
        act(() => result.current.sleep.startSleepTimer(5));
        act(() => result.current.player.playMedia(film));
        expect(result.current.sleep.sleepTimer).toBeNull();

        await act(async () => result.current.player.playQueue([track('1')], 0));
        act(() => result.current.sleep.startSleepTimer('endOfTrack'));
        await act(() => result.current.player.closePlayer());
        expect(result.current.sleep.sleepTimer).toBeNull();
    });
});
