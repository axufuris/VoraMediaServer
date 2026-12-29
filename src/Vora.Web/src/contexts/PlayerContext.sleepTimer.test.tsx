import { afterEach, beforeEach, describe, it, expect, vi } from 'vitest';
import { act, renderHook } from '@testing-library/react';
import type { ReactNode } from 'react';
import { PlayerProvider } from './PlayerContext';
import { usePlayer, type PlayableMedia } from './usePlayer';
import { SLEEP_FADE_MS, SLEEP_FADE_STEPS, SLEEP_WAIT_FOR_NEXT_MS, useSleepTimer } from './useSleepTimer';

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
const STEP_MS = SLEEP_FADE_MS / SLEEP_FADE_STEPS;

const wrapper = ({ children }: { children: ReactNode }) => <PlayerProvider>{children}</PlayerProvider>;
const track = (id: string): PlayableMedia => ({ id, title: `Track ${id}`, streamUrl: '', playbackContextType: 'Music' });
const episode: PlayableMedia = { id: 'ep', title: 'Episode', streamUrl: 'https://example.test/ep.mp3', playbackContextType: 'Podcast' };
const station: PlayableMedia = { id: 'kexp', title: 'KEXP', streamUrl: 'https://example.test/kexp', playbackContextType: 'LiveRadio' };
const film: PlayableMedia = { id: 'film', title: 'Film', streamUrl: 'https://example.test/film.m3u8', sessionId: 'session' };

let paused = false;
let pauses = 0;

const mount = () => {
    const rendered = renderHook(() => ({ player: usePlayer(), sleep: useSleepTimer() }), { wrapper });
    const video = document.createElement('video');
    rendered.result.current.player.videoRef.current = video;
    return { ...rendered, video };
};

const playTwoSongs = async (count = 2) => {
    const mounted = mount();
    await act(async () => mounted.result.current.player.playQueue(Array.from({ length: count }, (_, i) => track(String(i + 1))), 0));
    act(() => { mounted.video.dispatchEvent(new Event('play')); });
    return mounted;
};

const play = async (media: PlayableMedia) => {
    const mounted = mount();
    await act(async () => mounted.result.current.player.playMedia(media));
    act(() => { mounted.video.dispatchEvent(new Event('play')); });
    return mounted;
};

const advance = (ms: number) => act(() => { vi.advanceTimersByTime(ms); });

beforeEach(() => {
    vi.useFakeTimers();
    localStorage.clear();
    paused = false;
    pauses = 0;
    vi.spyOn(HTMLMediaElement.prototype, 'load').mockImplementation(() => { });
    vi.spyOn(HTMLMediaElement.prototype, 'play').mockImplementation(() => Promise.resolve());
    vi.spyOn(HTMLMediaElement.prototype, 'paused', 'get').mockImplementation(() => paused);
    vi.spyOn(HTMLMediaElement.prototype, 'pause').mockImplementation(function (this: HTMLMediaElement) {
        pauses += 1;
        paused = true;
        this.dispatchEvent(new Event('pause'));
    });
});

afterEach(() => {
    vi.useRealTimers();
    vi.restoreAllMocks();
});

describe('the sleep timer', () => {
    it('fades the music out over ten seconds, then pauses it, keeps the queue and puts the volume back', async () => {
        const { result, video } = await playTwoSongs();
        act(() => result.current.sleep.startSleepTimer(5));

        advance(5 * MINUTE);
        expect(result.current.player.isPlaying).toBe(true);
        expect(video.volume).toBe(1);

        advance(STEP_MS);
        expect(video.volume).toBeCloseTo(1 - 1 / SLEEP_FADE_STEPS);

        advance(SLEEP_FADE_MS / 2 - STEP_MS);
        expect(video.volume).toBeCloseTo(0.5);
        expect(result.current.player.isPlaying).toBe(true);
        expect(pauses).toBe(0);

        advance(SLEEP_FADE_MS / 2 - STEP_MS);
        expect(video.volume).toBeCloseTo(1 / SLEEP_FADE_STEPS);
        expect(result.current.sleep.sleepTimer).not.toBeNull();

        advance(STEP_MS);
        expect(pauses).toBe(1);
        expect(result.current.player.isPlaying).toBe(false);
        expect(video.volume).toBe(1);
        expect(result.current.sleep.sleepTimer).toBeNull();
        expect(result.current.player.queue).toHaveLength(2);
        expect(result.current.player.currentMedia?.id).toBe('1');
    });

    it('fades from the volume slider and gives it back, and the slider still works during the fade', async () => {
        const { result, video } = await playTwoSongs();
        act(() => result.current.player.setVolume(0.6));
        act(() => result.current.sleep.startSleepTimer(5));

        advance(5 * MINUTE + SLEEP_FADE_MS / 2);
        expect(video.volume).toBeCloseTo(0.3);
        expect(result.current.player.volume).toBe(0.6);

        act(() => result.current.player.setVolume(0.8));
        expect(video.volume).toBeCloseTo(0.4);

        advance(SLEEP_FADE_MS / 2);
        expect(result.current.player.isPlaying).toBe(false);
        expect(video.volume).toBeCloseTo(0.8);
    });

    it('puts the volume back and keeps playing when it is cancelled during the fade', async () => {
        const { result, video } = await playTwoSongs();
        act(() => result.current.sleep.startSleepTimer(5));
        advance(5 * MINUTE + SLEEP_FADE_MS / 2);
        expect(video.volume).toBeCloseTo(0.5);

        act(() => result.current.sleep.cancelSleepTimer());
        expect(video.volume).toBe(1);
        expect(result.current.sleep.sleepTimer).toBeNull();

        advance(SLEEP_FADE_MS);
        expect(video.volume).toBe(1);
        expect(pauses).toBe(0);
        expect(result.current.player.isPlaying).toBe(true);
    });

    it('starts over at full volume when another time is picked during the fade', async () => {
        const { result, video } = await playTwoSongs();
        act(() => result.current.sleep.startSleepTimer(5));
        advance(5 * MINUTE + SLEEP_FADE_MS / 2);

        act(() => result.current.sleep.startSleepTimer(15));
        expect(video.volume).toBe(1);

        advance(SLEEP_FADE_MS);
        expect(video.volume).toBe(1);
        expect(result.current.player.isPlaying).toBe(true);

        advance(15 * MINUTE - SLEEP_FADE_MS);
        advance(SLEEP_FADE_MS);
        expect(result.current.player.isPlaying).toBe(false);
    });

    it('keeps counting across songs and keeps fading when the song changes during the fade', async () => {
        const { result, video } = await playTwoSongs(3);
        act(() => result.current.sleep.startSleepTimer(5));
        advance(4 * MINUTE);
        await act(async () => result.current.player.nextTrack());
        act(() => { video.dispatchEvent(new Event('play')); });

        advance(MINUTE + SLEEP_FADE_MS / 2);
        expect(video.volume).toBeCloseTo(0.5);

        await act(async () => result.current.player.nextTrack());
        expect(video.volume).toBeCloseTo(0.5);

        advance(SLEEP_FADE_MS / 2);
        expect(pauses).toBe(1);
        expect(result.current.player.isPlaying).toBe(false);
        expect(video.volume).toBe(1);
    });

    it('mutes and pauses the next song when it starts, if the time ran out between two songs, without polling', async () => {
        const { result, video } = await playTwoSongs();
        act(() => result.current.sleep.startSleepTimer(5));
        paused = true;

        advance(5 * MINUTE);
        expect(video.volume).toBe(0);
        expect(result.current.sleep.sleepTimer).not.toBeNull();
        expect(pauses).toBe(0);

        const pendingTimers = vi.getTimerCount();
        advance(10_000);
        expect(vi.getTimerCount()).toBe(pendingTimers);
        expect(pauses).toBe(0);

        paused = false;
        act(() => { video.dispatchEvent(new Event('play')); });
        expect(pauses).toBe(1);
        expect(result.current.player.isPlaying).toBe(false);
        expect(result.current.sleep.sleepTimer).toBeNull();
        expect(video.volume).toBe(1);
    });

    it('gives up waiting for a next song that never starts and puts the volume back', async () => {
        const { result, video } = await playTwoSongs();
        act(() => result.current.sleep.startSleepTimer(5));
        paused = true;
        advance(5 * MINUTE);

        advance(SLEEP_WAIT_FOR_NEXT_MS);
        expect(result.current.sleep.sleepTimer).toBeNull();
        expect(video.volume).toBe(1);

        paused = false;
        act(() => { video.dispatchEvent(new Event('play')); });
        expect(pauses).toBe(0);
        expect(result.current.player.isPlaying).toBe(true);
    });

    it('just ends when the music was paused by hand', async () => {
        const { result, video } = await playTwoSongs();
        act(() => result.current.sleep.startSleepTimer(5));
        act(() => result.current.player.togglePlayPause());
        expect(pauses).toBe(1);

        advance(5 * MINUTE);
        expect(result.current.sleep.sleepTimer).toBeNull();
        expect(video.volume).toBe(1);

        advance(SLEEP_WAIT_FOR_NEXT_MS);
        expect(pauses).toBe(1);
    });

    it('does nothing once it is turned off', async () => {
        const { result } = await playTwoSongs();
        act(() => result.current.sleep.startSleepTimer(5));
        act(() => result.current.sleep.cancelSleepTimer());

        advance(10 * MINUTE);
        expect(result.current.player.isPlaying).toBe(true);
        expect(pauses).toBe(0);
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

    it('fades out and pauses a podcast episode and a radio station too', async () => {
        for (const media of [episode, station]) {
            paused = false;
            pauses = 0;
            const { result, video, unmount } = await play(media);
            act(() => result.current.sleep.startSleepTimer(15));

            advance(15 * MINUTE + SLEEP_FADE_MS / 2);
            expect(video.volume).toBeCloseTo(0.5);
            expect(result.current.sleep.sleepTimer).not.toBeNull();

            advance(SLEEP_FADE_MS / 2);
            expect(pauses).toBe(1);
            expect(result.current.player.isPlaying).toBe(false);
            expect(video.volume).toBe(1);
            unmount();
        }
    });

    it('ends at the end of a podcast episode', async () => {
        const { result, video } = await play(episode);
        act(() => result.current.sleep.startSleepTimer('endOfTrack'));

        await act(async () => { video.dispatchEvent(new Event('ended')); });
        expect(result.current.sleep.sleepTimer).toBeNull();
    });

    it('remembers the last minutes picked on this device, 30 until one is', async () => {
        const first = mount();
        expect(first.result.current.sleep.lastMinutes).toBe(30);

        act(() => first.result.current.sleep.startSleepTimer(45));
        expect(first.result.current.sleep.lastMinutes).toBe(45);
        expect(localStorage.getItem('audio_last_sleep_minutes')).toBe('45');

        act(() => first.result.current.sleep.startSleepTimer('endOfTrack'));
        expect(first.result.current.sleep.lastMinutes).toBe(45);
        first.unmount();

        const second = mount();
        expect(second.result.current.sleep.lastMinutes).toBe(45);
    });

    it('is dropped when the player closes or a film starts, and leaves the volume as it was', async () => {
        const { result, video } = await playTwoSongs();
        act(() => result.current.sleep.startSleepTimer(5));
        advance(5 * MINUTE + SLEEP_FADE_MS / 2);
        act(() => result.current.player.playMedia(film));
        expect(result.current.sleep.sleepTimer).toBeNull();
        expect(video.volume).toBe(1);

        await act(async () => result.current.player.playQueue([track('1')], 0));
        act(() => result.current.sleep.startSleepTimer('endOfTrack'));
        await act(() => result.current.player.closePlayer());
        expect(result.current.sleep.sleepTimer).toBeNull();
    });
});
