import { afterEach, beforeEach, describe, it, expect, vi } from 'vitest';
import { act, renderHook } from '@testing-library/react';
import type { ReactNode } from 'react';
import { PlayerProvider } from './PlayerContext';
import { usePlayer, type PlayableMedia } from './usePlayer';
import { SLEEP_FADE_MS, SLEEP_FADE_STEPS, SLEEP_WAIT_FOR_NEXT_MS, useSleepTimer } from './useSleepTimer';
import { crossfadeStore } from '../utils/audioQuality';
import { announceProfileLeft } from '../utils/profileSessionEvents';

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
        if (paused) return;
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
        expect(result.current.sleep.stopping).toBe(false);

        advance(5 * MINUTE);
        expect(result.current.player.isPlaying).toBe(true);
        expect(video.volume).toBe(1);

        advance(STEP_MS);
        expect(video.volume).toBeCloseTo(1 - 1 / SLEEP_FADE_STEPS);
        expect(result.current.sleep.stopping).toBe(true);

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
        expect(result.current.sleep.stopping).toBe(false);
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

        await act(async () => { video.dispatchEvent(new Event('ended')); });
        expect(result.current.player.currentMedia?.id).toBe('3');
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
        expect(video.volume).toBe(0);

        act(() => result.current.player.togglePlayPause());
        expect(video.volume).toBe(1);
    });

    it('fades by the time that has passed, so a throttled tab still stops on time', async () => {
        const { result, video } = await playTwoSongs();
        act(() => result.current.sleep.startSleepTimer(5));
        advance(5 * MINUTE);

        act(() => { vi.setSystemTime(Date.now() + SLEEP_FADE_MS * 0.75); });
        advance(STEP_MS);
        expect(video.volume).toBeCloseTo(0.25 - 1 / SLEEP_FADE_STEPS);

        act(() => { vi.setSystemTime(Date.now() + SLEEP_FADE_MS); });
        advance(STEP_MS);
        expect(pauses).toBe(1);
        expect(video.volume).toBe(1);
    });

    describe('while it waits for the next song to start', () => {
        const waiting = async () => {
            const mounted = await playTwoSongs(3);
            act(() => mounted.result.current.sleep.startSleepTimer(5));
            paused = true;
            advance(5 * MINUTE);
            expect(mounted.video.volume).toBe(0);
            expect(mounted.result.current.sleep.stopping).toBe(true);
            return mounted;
        };

        const startsAgain = (video: HTMLVideoElement) => {
            paused = false;
            act(() => { video.dispatchEvent(new Event('play')); });
        };

        it('lets Next play the song the listener asked for, at full volume', async () => {
            const { result, video } = await waiting();
            await act(async () => result.current.player.nextTrack());
            expect(result.current.sleep.sleepTimer).toBeNull();
            expect(result.current.sleep.stopping).toBe(false);
            expect(video.volume).toBe(1);

            startsAgain(video);
            expect(pauses).toBe(0);
            expect(result.current.player.isPlaying).toBe(true);
            expect(result.current.player.currentMedia?.id).toBe('2');
        });

        it('lets Previous and a queue row play too', async () => {
            for (const pick of ['previous', 'row'] as const) {
                pauses = 0;
                const { result, video, unmount } = await waiting();
                await act(async () => {
                    if (pick === 'previous') result.current.player.previousTrack();
                    else result.current.player.jumpToQueueIndex(2);
                });
                expect(result.current.sleep.sleepTimer).toBeNull();
                expect(video.volume).toBe(1);

                startsAgain(video);
                expect(pauses).toBe(0);
                unmount();
            }
        });

        it('takes the slider as a wish to keep listening', async () => {
            const { result, video } = await waiting();
            act(() => result.current.player.setVolume(0.7));
            expect(result.current.sleep.sleepTimer).toBeNull();
            expect(video.volume).toBeCloseTo(0.7);

            startsAgain(video);
            expect(pauses).toBe(0);
            expect(video.volume).toBeCloseTo(0.7);
        });

        it('takes Pause as stop: the timer ends and the song that was loading stays paused', async () => {
            const { result, video } = await waiting();
            act(() => result.current.player.togglePlayPause());
            expect(result.current.sleep.sleepTimer).toBeNull();
            expect(result.current.sleep.stopping).toBe(false);
            expect(result.current.player.isPlaying).toBe(false);
            expect(video.volume).toBe(0);

            startsAgain(video);
            expect(pauses).toBe(2);
            expect(result.current.player.isPlaying).toBe(false);
            expect(result.current.sleep.sleepTimer).toBeNull();
            expect(video.volume).toBe(0);

            act(() => result.current.player.togglePlayPause());
            expect(video.volume).toBe(1);
            startsAgain(video);
            expect(pauses).toBe(2);
            expect(result.current.player.isPlaying).toBe(true);
        });

        it('keeps a station that is still tuning in paused after Pause', async () => {
            const { result, video } = await play(station);
            act(() => result.current.sleep.startSleepTimer(5));
            paused = true;
            advance(5 * MINUTE);
            expect(video.volume).toBe(0);

            act(() => result.current.player.togglePlayPause());
            expect(result.current.player.isPlaying).toBe(false);
            startsAgain(video);
            expect(result.current.player.isPlaying).toBe(false);
            expect(result.current.sleep.sleepTimer).toBeNull();
        });

        it('lets Play or Pause end the timer and do what was pressed', async () => {
            const { result, video } = await waiting();
            act(() => result.current.player.togglePlayPause());
            expect(result.current.sleep.sleepTimer).toBeNull();
            expect(video.volume).toBe(0);
            expect(pauses).toBe(1);
            expect(result.current.player.isPlaying).toBe(false);

            act(() => result.current.player.togglePlayPause());
            expect(video.volume).toBe(1);
            startsAgain(video);
            expect(pauses).toBe(1);
            expect(result.current.player.isPlaying).toBe(true);
        });

        it('lets a new album play', async () => {
            const { result, video } = await waiting();
            await act(async () => result.current.player.playQueue([track('9')], 0));
            expect(result.current.sleep.sleepTimer).toBeNull();

            startsAgain(video);
            expect(pauses).toBe(0);
            expect(result.current.player.currentMedia?.id).toBe('9');
        });
    });

    describe('while it fades', () => {
        const fading = async () => {
            const mounted = await playTwoSongs(3);
            act(() => mounted.result.current.sleep.startSleepTimer(5));
            advance(5 * MINUTE + SLEEP_FADE_MS / 2);
            expect(mounted.video.volume).toBeCloseTo(0.5);
            return mounted;
        };

        it('lets Next, Previous, a queue row, a new queue, a radio or a station take playback back at full volume', async () => {
            const picks = {
                next: (p: ReturnType<typeof usePlayer>) => p.nextTrack(),
                previous: (p: ReturnType<typeof usePlayer>) => p.previousTrack(),
                row: (p: ReturnType<typeof usePlayer>) => p.jumpToQueueIndex(2),
                queue: (p: ReturnType<typeof usePlayer>) => p.playQueue([track('9')], 0),
                radio: (p: ReturnType<typeof usePlayer>) => p.startRadio({ seedKind: 'Artist', seedArtistId: 'a' }, 'Radio', [track('8')]),
                station: (p: ReturnType<typeof usePlayer>) => p.playMedia(station),
            };
            for (const [name, pick] of Object.entries(picks)) {
                paused = false;
                pauses = 0;
                const { result, video, unmount } = await fading();
                await act(async () => pick(result.current.player));
                expect([name, result.current.sleep.sleepTimer]).toEqual([name, null]);
                expect(video.volume).toBe(1);

                act(() => { video.dispatchEvent(new Event('play')); });
                advance(SLEEP_FADE_MS);
                expect([name, pauses]).toEqual([name, 0]);
                expect(video.volume).toBe(1);
                unmount();
            }
        });

        it('just pauses on Pause and ends the timer', async () => {
            const { result, video } = await fading();
            act(() => result.current.player.togglePlayPause());
            expect(pauses).toBe(1);
            expect(result.current.player.isPlaying).toBe(false);
            expect(result.current.sleep.sleepTimer).toBeNull();
            expect(video.volume).toBe(1);

            advance(SLEEP_FADE_MS + SLEEP_WAIT_FOR_NEXT_MS);
            expect(pauses).toBe(1);

            act(() => result.current.player.togglePlayPause());
            paused = false;
            act(() => { video.dispatchEvent(new Event('play')); });
            expect(pauses).toBe(1);
            expect(result.current.player.isPlaying).toBe(true);
        });
    });

    it('is cancelled when the profile is left, and the music plays on at full volume', async () => {
        const { result, video } = await playTwoSongs();
        act(() => result.current.sleep.startSleepTimer(5));
        advance(5 * MINUTE + SLEEP_FADE_MS / 2);

        act(() => announceProfileLeft());
        expect(result.current.sleep.sleepTimer).toBeNull();
        expect(video.volume).toBe(1);

        advance(SLEEP_FADE_MS);
        expect(pauses).toBe(0);
        expect(result.current.player.isPlaying).toBe(true);

        act(() => result.current.sleep.startSleepTimer('endOfTrack'));
        act(() => { window.dispatchEvent(new StorageEvent('storage', { key: null })); });
        expect(result.current.sleep.sleepTimer).toBeNull();
    });

    it('gives up waiting after a minute as a stop: shown paused, and a song that loads later stays paused', async () => {
        const { result, video } = await playTwoSongs();
        act(() => result.current.sleep.startSleepTimer(5));
        paused = true;
        advance(5 * MINUTE);

        advance(SLEEP_WAIT_FOR_NEXT_MS);
        expect(result.current.sleep.sleepTimer).toBeNull();
        expect(result.current.sleep.stopping).toBe(false);
        expect(result.current.player.isPlaying).toBe(false);
        expect(video.volume).toBe(0);

        paused = false;
        act(() => { video.dispatchEvent(new Event('play')); });
        expect(pauses).toBe(1);
        expect(result.current.player.isPlaying).toBe(false);
        expect(video.volume).toBe(0);

        act(() => result.current.player.togglePlayPause());
        expect(video.volume).toBe(1);
        act(() => { video.dispatchEvent(new Event('play')); });
        expect(pauses).toBe(1);
        expect(result.current.player.isPlaying).toBe(true);
    });

    it('gives the volume back when Play is pressed after it gave up and nothing ever loaded', async () => {
        const { result, video } = await playTwoSongs();
        act(() => result.current.sleep.startSleepTimer(5));
        paused = true;
        advance(5 * MINUTE + SLEEP_WAIT_FOR_NEXT_MS);
        expect(video.volume).toBe(0);

        act(() => result.current.player.togglePlayPause());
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

    it('stops at the end of a repeated song instead of playing it again', async () => {
        const { result, video } = await playTwoSongs();
        act(() => { result.current.player.cycleRepeatMode(); result.current.player.cycleRepeatMode(); });
        expect(result.current.player.repeatMode).toBe('one');
        const plays = vi.mocked(HTMLMediaElement.prototype.play).mock.calls.length;
        act(() => result.current.sleep.startSleepTimer('endOfTrack'));

        await act(async () => { video.dispatchEvent(new Event('ended')); });
        expect(result.current.sleep.sleepTimer).toBeNull();
        expect(result.current.player.currentMedia?.id).toBe('1');
        expect(vi.mocked(HTMLMediaElement.prototype.play).mock.calls.length).toBe(plays);
    });

    it('ends quietly on the last song of the queue', async () => {
        const { result, video } = await playTwoSongs(1);
        act(() => result.current.sleep.startSleepTimer('endOfTrack'));

        await act(async () => { video.dispatchEvent(new Event('ended')); });
        expect(result.current.sleep.sleepTimer).toBeNull();
        expect(result.current.player.currentMedia?.id).toBe('1');
        expect(result.current.player.isPlaying).toBe(false);
    });

    it('keeps fading on a new player element that takes over during the fade', async () => {
        const { result, video } = await playTwoSongs(3);
        act(() => result.current.sleep.startSleepTimer(5));
        advance(5 * MINUTE + SLEEP_FADE_MS / 2);
        expect(video.volume).toBeCloseTo(0.5);

        const next = document.createElement('video');
        result.current.player.videoRef.current = next;
        await act(async () => { video.dispatchEvent(new Event('ended')); });
        expect(next.volume).toBeCloseTo(0.5);
        act(() => { next.dispatchEvent(new Event('play')); });

        advance(SLEEP_FADE_MS / 2);
        expect(pauses).toBe(1);
        expect(next.volume).toBe(1);
        expect(result.current.sleep.sleepTimer).toBeNull();
    });

    it('drops End of track when a station starts, since a station never ends', async () => {
        const { result } = await playTwoSongs();
        act(() => result.current.sleep.startSleepTimer('endOfTrack'));
        await act(async () => result.current.player.playMedia(station));
        expect(result.current.player.currentMedia?.id).toBe('kexp');
        expect(result.current.sleep.sleepTimer).toBeNull();

        act(() => result.current.sleep.startSleepTimer(15));
        expect(result.current.sleep.sleepTimer?.kind).toBe('duration');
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

    it('starts from 30 minutes when the saved pick cannot be read', () => {
        const read = Storage.prototype.getItem;
        vi.spyOn(Storage.prototype, 'getItem').mockImplementation(function (this: Storage, key: string) {
            if (key === 'audio_last_sleep_minutes') throw new Error('SecurityError');
            return read.call(this, key);
        });
        const { result } = mount();
        expect(result.current.sleep.lastMinutes).toBe(30);
    });

    it('lights the minutes picked even when they cannot be saved, kept within 1 to 240', () => {
        const { result } = mount();
        act(() => result.current.sleep.startSleepTimer(500));
        expect(result.current.sleep.lastMinutes).toBe(240);

        vi.spyOn(Storage.prototype, 'setItem').mockImplementation(() => { throw new Error('QuotaExceededError'); });
        act(() => result.current.sleep.startSleepTimer(45));
        expect(result.current.sleep.lastMinutes).toBe(45);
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

class FakeNode {
    connected: FakeNode[] = [];
    connect(target: FakeNode) { this.connected.push(target); return target; }
    disconnect() { this.connected = []; }
}

class FakeParam {
    value = 1;
    cancels = 0;
    ramps: number[] = [];
    cancelScheduledValues() { this.cancels += 1; }
    setValueAtTime(value: number) { this.value = value; }
    linearRampToValueAtTime(value: number) { this.ramps.push(value); }
}

class FakeGain extends FakeNode {
    gain = new FakeParam();
}

const graph = { gains: [] as FakeGain[] };

class FakeAudioContext {
    state = 'running';
    currentTime = 0;
    destination = new FakeNode();
    createGain() {
        const gain = new FakeGain();
        graph.gains.push(gain);
        return gain;
    }
    createAnalyser() { return Object.assign(new FakeNode(), { fftSize: 0, smoothingTimeConstant: 0 }); }
    createBiquadFilter() { return Object.assign(new FakeNode(), { type: '', frequency: new FakeParam(), gain: new FakeParam(), Q: new FakeParam() }); }
    createMediaElementSource(element: HTMLMediaElement) { return Object.assign(new FakeNode(), { mediaElement: element }); }
    resume() { return Promise.resolve(); }
}

describe('the sleep timer with music in the Web Audio graph', () => {
    let position = 0;

    beforeEach(() => {
        graph.gains = [];
        position = 0;
        vi.stubGlobal('AudioContext', FakeAudioContext);
        vi.spyOn(HTMLMediaElement.prototype, 'duration', 'get').mockImplementation(() => 200);
        vi.spyOn(HTMLMediaElement.prototype, 'currentTime', 'get').mockImplementation(() => position);
    });

    afterEach(() => {
        vi.unstubAllGlobals();
    });

    const crossfadeGain = () => graph.gains[0];
    const sleepGain = () => graph.gains[1];

    const at = (video: HTMLVideoElement, seconds: number) => {
        position = seconds;
        act(() => { video.dispatchEvent(new Event('timeupdate')); });
    };

    it('fades its own gain, leaving the element volume, which iOS Safari ignores, and the crossfade gain alone', async () => {
        crossfadeStore.set(5);
        const { result, video } = await playTwoSongs();
        act(() => { video.dispatchEvent(new Event('durationchange')); });
        expect(graph.gains).toHaveLength(2);
        expect(crossfadeGain().connected).toContain(sleepGain());
        act(() => result.current.sleep.startSleepTimer(5));

        advance(5 * MINUTE + SLEEP_FADE_MS / 2);
        expect(sleepGain().gain.value).toBeCloseTo(0.5);
        expect(video.volume).toBe(1);

        at(video, 30);
        expect(crossfadeGain().gain.value).toBe(1);
        expect(sleepGain().gain.value).toBeCloseTo(0.5);

        act(() => { window.dispatchEvent(new Event('audio-eq-changed')); });
        expect(sleepGain().gain.value).toBeCloseTo(0.5);
        expect(crossfadeGain().connected).toContain(sleepGain());

        act(() => result.current.player.setVolume(0.6));
        expect(video.volume).toBeCloseTo(0.6);
        expect(sleepGain().gain.value).toBeCloseTo(0.5);

        advance(SLEEP_FADE_MS / 2);
        expect(pauses).toBe(1);
        expect(sleepGain().gain.value).toBe(1);
        expect(video.volume).toBeCloseTo(0.6);
    });

    it('lets a crossfade already fading the song out finish when End of track is picked, then puts the gain back', async () => {
        crossfadeStore.set(5);
        const { result, video } = await playTwoSongs();
        act(() => { video.dispatchEvent(new Event('durationchange')); });

        at(video, 197);
        expect(crossfadeGain().gain.ramps).toContain(0.01);
        const cancels = crossfadeGain().gain.cancels;
        crossfadeGain().gain.value = 0.4;

        act(() => result.current.sleep.startSleepTimer('endOfTrack'));
        at(video, 198);
        expect(crossfadeGain().gain.cancels).toBe(cancels);
        expect(crossfadeGain().gain.value).toBe(0.4);

        await act(async () => { video.dispatchEvent(new Event('ended')); });
        expect(result.current.sleep.sleepTimer).toBeNull();
        expect(result.current.player.currentMedia?.id).toBe('1');
        expect(crossfadeGain().gain.value).toBe(1);
        expect(crossfadeGain().gain.cancels).toBeGreaterThan(cancels);
    });

    it('starts no crossfade into the next song when it will stop at the end of this one', async () => {
        crossfadeStore.set(5);
        const { result, video } = await playTwoSongs();
        act(() => { video.dispatchEvent(new Event('durationchange')); });
        act(() => result.current.sleep.startSleepTimer('endOfTrack'));

        at(video, 197);
        expect(crossfadeGain().gain.ramps).not.toContain(0.01);
    });
});
