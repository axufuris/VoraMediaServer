import { afterEach, beforeEach, describe, it, expect, vi } from 'vitest';
import { act, renderHook } from '@testing-library/react';
import type { ReactNode } from 'react';
import { PlayerProvider } from './PlayerContext';
import { usePlayer, type PlayableMedia } from './usePlayer';
import { SLEEP_FADE_MS, SLEEP_FADE_STEPS, SLEEP_WAIT_FOR_NEXT_MS, useSleepTimer } from './useSleepTimer';
import { crossfadeStore } from '../utils/audioQuality';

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
    it('fades the music out over ten seconds, then pauses it, keeps the queue and stays silent until the next play', async () => {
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
        expect(video.muted).toBe(false);

        advance(STEP_MS);
        expect(pauses).toBe(1);
        expect(result.current.player.isPlaying).toBe(false);
        expect(video.volume).toBe(0);
        expect(video.muted).toBe(true);
        expect(result.current.sleep.sleepTimer).toBeNull();
        expect(result.current.player.queue).toHaveLength(2);
        expect(result.current.player.currentMedia?.id).toBe('1');

        act(() => result.current.player.togglePlayPause());
        expect(video.volume).toBe(1);
        expect(video.muted).toBe(false);
    });

    it('gives the volume back on a Play that reaches the element without the player, such as a media key with no media session', async () => {
        const { result, video } = await playTwoSongs();
        act(() => result.current.sleep.startSleepTimer(5));
        advance(5 * MINUTE + SLEEP_FADE_MS);
        expect(video.volume).toBe(0);

        paused = false;
        act(() => { video.dispatchEvent(new Event('play')); });
        expect(video.volume).toBe(1);
        expect(video.muted).toBe(false);
        expect(pauses).toBe(1);
        expect(result.current.player.isPlaying).toBe(true);
    });

    it('fades from the volume slider and gives it back on the next play, and the slider still works during the fade', async () => {
        const { result, video } = await playTwoSongs();
        act(() => result.current.player.setVolume(0.6));
        act(() => result.current.sleep.startSleepTimer(5));

        advance(5 * MINUTE + SLEEP_FADE_MS / 2);
        expect(video.volume).toBeCloseTo(0.3);
        expect(result.current.player.volume).toBe(0.6);

        act(() => result.current.player.setVolume(0.8));
        expect(video.volume).toBeCloseTo(0.4);
        expect(result.current.sleep.sleepTimer).not.toBeNull();

        advance(SLEEP_FADE_MS / 2);
        expect(result.current.player.isPlaying).toBe(false);
        expect(video.volume).toBe(0);

        act(() => result.current.player.togglePlayPause());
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
        expect(result.current.sleep.sleepTimer).not.toBeNull();

        advance(MINUTE + SLEEP_FADE_MS / 2);
        expect(video.volume).toBeCloseTo(0.5);

        await act(async () => { video.dispatchEvent(new Event('ended')); });
        expect(result.current.player.currentMedia?.id).toBe('3');
        expect(video.volume).toBeCloseTo(0.5);

        advance(SLEEP_FADE_MS / 2);
        expect(pauses).toBe(1);
        expect(result.current.player.isPlaying).toBe(false);
        expect(video.volume).toBe(0);
    });

    it('mutes and pauses the next song when it starts, if the time ran out between two songs, without polling', async () => {
        const { result, video } = await playTwoSongs();
        act(() => result.current.sleep.startSleepTimer(5));
        paused = true;

        advance(5 * MINUTE);
        expect(video.volume).toBe(0);
        expect(video.muted).toBe(true);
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
        expect(video.muted).toBe(true);

        act(() => result.current.player.togglePlayPause());
        expect(video.volume).toBe(1);
        expect(video.muted).toBe(false);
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
        expect(video.volume).toBe(0);
    });

    describe('while it waits for the next song to start', () => {
        const waiting = async () => {
            const mounted = await playTwoSongs(3);
            act(() => mounted.result.current.sleep.startSleepTimer(5));
            paused = true;
            advance(5 * MINUTE);
            expect(mounted.video.volume).toBe(0);
            return mounted;
        };

        const startsAgain = (video: HTMLVideoElement) => {
            paused = false;
            act(() => { video.dispatchEvent(new Event('play')); });
        };

        it('keeps the timer through Next, Previous and a queue row, and pauses the song they start, as Android and iOS do', async () => {
            for (const pick of ['next', 'previous', 'row'] as const) {
                pauses = 0;
                const { result, video, unmount } = await waiting();
                await act(async () => {
                    if (pick === 'next') result.current.player.nextTrack();
                    else if (pick === 'previous') result.current.player.previousTrack();
                    else result.current.player.jumpToQueueIndex(2);
                });
                expect([pick, result.current.sleep.sleepTimer?.kind]).toEqual([pick, 'duration']);
                expect(video.volume).toBe(0);

                startsAgain(video);
                expect([pick, pauses]).toEqual([pick, 1]);
                expect(result.current.player.isPlaying).toBe(false);
                expect(result.current.sleep.sleepTimer).toBeNull();
                expect(video.volume).toBe(0);
                unmount();
            }
        });

        it('keeps the timer when the slider moves', async () => {
            const { result, video } = await waiting();
            act(() => result.current.player.setVolume(0.7));
            expect(result.current.sleep.sleepTimer).not.toBeNull();
            expect(video.volume).toBe(0);

            startsAgain(video);
            expect(pauses).toBe(1);
            expect(video.volume).toBe(0);

            act(() => result.current.player.togglePlayPause());
            expect(video.volume).toBeCloseTo(0.7);
        });

        it('takes Pause as stop: the timer ends and the song that was loading stays paused', async () => {
            const { result, video } = await waiting();
            act(() => result.current.player.togglePlayPause());
            expect(result.current.sleep.sleepTimer).toBeNull();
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

        it('plays at full volume on Play after Pause', async () => {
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

        it('pauses a new album that starts in the wait too', async () => {
            const { result, video } = await waiting();
            await act(async () => result.current.player.playQueue([track('9')], 0));
            expect(result.current.sleep.sleepTimer).not.toBeNull();

            startsAgain(video);
            expect(pauses).toBe(1);
            expect(result.current.player.currentMedia?.id).toBe('9');
            expect(result.current.player.isPlaying).toBe(false);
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

        it('keeps fading through Next, Previous, a queue row, a new queue, a radio or a station, and pauses what they started, as Android and iOS do', async () => {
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
                expect([name, result.current.sleep.sleepTimer?.kind]).toEqual([name, 'duration']);
                expect(video.volume).toBeCloseTo(0.5);

                act(() => { video.dispatchEvent(new Event('play')); });
                expect(video.volume).toBeCloseTo(0.5);
                advance(SLEEP_FADE_MS / 2);
                expect([name, pauses]).toEqual([name, 1]);
                expect(result.current.sleep.sleepTimer).toBeNull();
                expect(video.volume).toBe(0);
                unmount();
            }
        });

        it('keeps fading after Pause and Play, and pauses at the end', async () => {
            const { result, video } = await fading();
            act(() => result.current.player.togglePlayPause());
            expect(pauses).toBe(1);
            expect(result.current.player.isPlaying).toBe(false);
            expect(result.current.sleep.sleepTimer).not.toBeNull();

            act(() => result.current.player.togglePlayPause());
            paused = false;
            act(() => { video.dispatchEvent(new Event('play')); });
            expect(result.current.player.isPlaying).toBe(true);
            expect(video.volume).toBeLessThan(0.6);

            advance(SLEEP_FADE_MS / 2);
            expect(pauses).toBe(2);
            expect(result.current.player.isPlaying).toBe(false);
            expect(result.current.sleep.sleepTimer).toBeNull();
        });

        it('ends at the end of the fade after a Pause, with the volume back for the next Play', async () => {
            const { result, video } = await fading();
            act(() => result.current.player.togglePlayPause());
            expect(result.current.sleep.sleepTimer).not.toBeNull();

            advance(SLEEP_FADE_MS / 2);
            expect(result.current.sleep.sleepTimer).toBeNull();
            expect(pauses).toBe(1);
            expect(video.volume).toBe(1);

            advance(SLEEP_WAIT_FOR_NEXT_MS);
            act(() => result.current.player.togglePlayPause());
            paused = false;
            act(() => { video.dispatchEvent(new Event('play')); });
            expect(pauses).toBe(1);
            expect(result.current.player.isPlaying).toBe(true);
        });
    });

    it('keeps running when the profile is switched or another tab signs out, since the music plays on', async () => {
        const { result, video } = await playTwoSongs();
        act(() => result.current.sleep.startSleepTimer(5));
        localStorage.removeItem('profile_token');
        act(() => { window.dispatchEvent(new StorageEvent('storage', { key: null })); });
        act(() => { window.dispatchEvent(new StorageEvent('storage', { key: 'profile_token', oldValue: 'a', newValue: null })); });
        expect(result.current.sleep.sleepTimer?.kind).toBe('duration');

        advance(5 * MINUTE + SLEEP_FADE_MS);
        expect(pauses).toBe(1);
        expect(video.volume).toBe(0);
    });

    it('gives up waiting after a minute as a stop: shown paused, and a song that loads later stays paused', async () => {
        const { result, video } = await playTwoSongs();
        act(() => result.current.sleep.startSleepTimer(5));
        paused = true;
        advance(5 * MINUTE);

        advance(SLEEP_WAIT_FOR_NEXT_MS);
        expect(result.current.sleep.sleepTimer).toBeNull();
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
        expect(next.volume).toBe(0);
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
            expect(video.volume).toBe(0);
            expect(video.muted).toBe(true);

            act(() => result.current.player.togglePlayPause());
            expect(video.volume).toBe(1);
            expect(video.muted).toBe(false);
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
        expect(video.muted).toBe(false);

        await act(async () => result.current.player.playQueue([track('1')], 0));
        act(() => result.current.sleep.startSleepTimer('endOfTrack'));
        await act(() => result.current.player.closePlayer());
        expect(result.current.sleep.sleepTimer).toBeNull();
    });

    it('gives the volume back when the player is closed after the timer stopped it', async () => {
        const { result, video } = await playTwoSongs();
        act(() => result.current.sleep.startSleepTimer(5));
        advance(5 * MINUTE + SLEEP_FADE_MS);
        expect(video.volume).toBe(0);

        await act(() => result.current.player.closePlayer());
        expect(video.volume).toBe(1);
        expect(video.muted).toBe(false);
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
    followsRamps = false;
    linearRampToValueAtTime(value: number) {
        this.ramps.push(value);
        if (this.followsRamps) this.value = value;
    }
}

class FakeGain extends FakeNode {
    gain = new FakeParam();
}

const graph = { gains: [] as FakeGain[], sources: [] as HTMLMediaElement[], filters: 0 };

class FakeAudioContext {
    state = 'running';
    currentTime = 0;
    destination = new FakeNode();
    createGain() {
        const gain = new FakeGain();
        gain.gain.followsRamps = graph.gains.length === 1;
        graph.gains.push(gain);
        return gain;
    }
    createAnalyser() { return Object.assign(new FakeNode(), { fftSize: 0, smoothingTimeConstant: 0 }); }
    createBiquadFilter() { graph.filters += 1; return Object.assign(new FakeNode(), { type: '', frequency: new FakeParam(), gain: new FakeParam(), Q: new FakeParam() }); }
    createMediaElementSource(element: HTMLMediaElement) { graph.sources.push(element); return Object.assign(new FakeNode(), { mediaElement: element }); }
    resume() { return Promise.resolve(); }
}

describe('the sleep timer in the Web Audio graph', () => {
    let position = 0;

    beforeEach(() => {
        graph.gains = [];
        graph.sources = [];
        graph.filters = 0;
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

        expect(sleepGain().gain.ramps.length).toBeGreaterThan(SLEEP_FADE_STEPS / 4);

        advance(SLEEP_FADE_MS / 2);
        expect(pauses).toBe(1);
        expect(sleepGain().gain.value).toBe(0);
        expect(video.muted).toBe(true);
        expect(video.volume).toBeCloseTo(0.6);

        act(() => result.current.player.togglePlayPause());
        expect(sleepGain().gain.value).toBe(1);
        expect(video.muted).toBe(false);
    });

    it('fades a station through the sleep gain too, with no equalizer, and keeps a station that stalled and tunes in again silent in the graph', async () => {
        localStorage.setItem('audio_eq_preset', 'BassBoost');
        const { result, video } = await play(station);
        await act(async () => { await Promise.resolve(); });
        expect(graph.sources).toEqual([video]);
        expect(graph.filters).toBe(0);
        act(() => result.current.sleep.startSleepTimer(5));

        advance(5 * MINUTE + SLEEP_FADE_MS / 2);
        expect(sleepGain().gain.value).toBeCloseTo(0.5, 1);
        expect(video.volume).toBe(1);

        paused = true;
        advance(SLEEP_FADE_MS / 2 + SLEEP_WAIT_FOR_NEXT_MS);
        expect(result.current.player.isPlaying).toBe(false);
        expect(sleepGain().gain.value).toBe(0);
        expect(video.muted).toBe(true);

        paused = false;
        act(() => { video.dispatchEvent(new Event('play')); });
        expect(pauses).toBe(1);
        expect(sleepGain().gain.value).toBe(0);
    });

    it('leaves a podcast episode, which comes from another site, out of the graph and fades its element', async () => {
        const { result, video } = await play(episode);
        await act(async () => { await Promise.resolve(); });
        expect(graph.sources).toEqual([]);
        act(() => result.current.sleep.startSleepTimer(5));

        advance(5 * MINUTE + SLEEP_FADE_MS / 2);
        expect(video.volume).toBeCloseTo(0.5);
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
