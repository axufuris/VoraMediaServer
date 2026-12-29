import { afterEach, beforeEach, describe, it, expect, vi } from 'vitest';
import { act, renderHook } from '@testing-library/react';
import type { ReactNode } from 'react';
import { PlayerProvider } from './PlayerContext';
import { usePlayer, type PlayableMedia } from './usePlayer';
import { SLEEP_FADE_MS, SLEEP_FADE_STEPS, useSleepTimer } from './useSleepTimer';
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
const channel: PlayableMedia = { id: 'bbc', title: 'BBC One', streamUrl: 'https://example.test/bbc', playbackContextType: 'LiveTv' };

let paused = false;
let pauses = 0;
let mutedAtPause: boolean[] = [];

const mount = () => {
    const rendered = renderHook(() => ({ player: usePlayer(), sleep: useSleepTimer() }), { wrapper });
    const video = document.createElement('video');
    document.body.appendChild(video);
    rendered.result.current.player.videoRef.current = video;
    return { ...rendered, video };
};

const playTwoSongs = async (count = 2, start = 0) => {
    const mounted = mount();
    await act(async () => mounted.result.current.player.playQueue(Array.from({ length: count }, (_, i) => track(String(i + 1))), start));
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
    mutedAtPause = [];
    vi.spyOn(HTMLMediaElement.prototype, 'load').mockImplementation(() => { });
    vi.spyOn(HTMLMediaElement.prototype, 'play').mockImplementation(() => Promise.resolve());
    vi.spyOn(HTMLMediaElement.prototype, 'paused', 'get').mockImplementation(() => paused);
    vi.spyOn(HTMLMediaElement.prototype, 'pause').mockImplementation(function (this: HTMLMediaElement) {
        pauses += 1;
        mutedAtPause.push(this.muted);
        if (paused) return;
        paused = true;
        this.dispatchEvent(new Event('pause'));
    });
});

afterEach(() => {
    document.querySelectorAll('video').forEach(video => video.remove());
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
        expect(mutedAtPause).toEqual([false]);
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

    it('pauses again a Play sent straight to the element during the stop, by a browser without a media session, and keeps it silent until Play', async () => {
        const { result, video } = await playTwoSongs();
        act(() => result.current.sleep.startSleepTimer(5));
        advance(5 * MINUTE + SLEEP_FADE_MS);
        expect(video.volume).toBe(0);
        expect(pauses).toBe(1);

        paused = false;
        act(() => { video.dispatchEvent(new Event('play')); });
        expect(pauses).toBe(2);
        expect(paused).toBe(true);
        expect(result.current.player.isPlaying).toBe(false);
        expect(video.volume).toBe(0);
        expect(video.muted).toBe(true);

        act(() => result.current.player.togglePlayPause());
        expect(video.volume).toBe(1);
        expect(video.muted).toBe(false);
        paused = false;
        act(() => { video.dispatchEvent(new Event('play')); });
        expect(pauses).toBe(2);
        expect(result.current.player.isPlaying).toBe(true);
    });

    it('shows Play at once when Pause is pressed on a song that is still loading', async () => {
        const { result } = await playTwoSongs();
        paused = true;
        act(() => result.current.player.togglePlayPause());
        expect(result.current.player.isPlaying).toBe(false);
    });

    it('keeps a song, episode, station, film or channel paused when it arrives at once after one press of Pause while it loaded, until Play', async () => {
        for (const media of [track('1'), episode, station, film, channel]) {
            paused = true;
            pauses = 0;
            const { result, video, unmount } = mount();
            await act(async () => result.current.player.playMedia(media));
            expect([media.id, result.current.player.isPlaying]).toEqual([media.id, true]);

            act(() => result.current.player.togglePlayPause());
            expect([media.id, result.current.player.isPlaying]).toEqual([media.id, false]);

            Object.defineProperty(video, 'readyState', { configurable: true, get: () => HTMLMediaElement.HAVE_ENOUGH_DATA });
            act(() => {
                video.dispatchEvent(new Event('canplay'));
                video.dispatchEvent(new Event('loadedmetadata'));
                result.current.player.playIfWanted(video);
            });
            expect([media.id, vi.mocked(HTMLMediaElement.prototype.play).mock.calls.length, paused, result.current.player.isPlaying]).toEqual([media.id, 0, true, false]);
            expect([video.volume, video.muted]).toEqual([1, false]);

            act(() => result.current.player.togglePlayPause());
            expect([media.id, vi.mocked(HTMLMediaElement.prototype.play).mock.calls.length, result.current.player.isPlaying]).toEqual([media.id, 1, true]);
            paused = false;
            act(() => { video.dispatchEvent(new Event('play')); });
            expect([media.id, pauses, result.current.player.isPlaying]).toEqual([media.id, 1, true]);
            vi.mocked(HTMLMediaElement.prototype.play).mockClear();
            unmount();
        }
    });

    it('asks nothing of the element after Pause while loading, however often the stream attaches again, and plays a Play from a media key, the browser or picture-in-picture', async () => {
        for (const media of [film, channel, track('1'), episode, station]) {
            paused = true;
            pauses = 0;
            const { result, video, unmount } = mount();
            await act(async () => result.current.player.playMedia(media));
            act(() => result.current.player.togglePlayPause());

            act(() => result.current.player.playIfWanted(video));
            act(() => { video.dispatchEvent(new Event('canplay')); });
            act(() => result.current.player.playIfWanted(video));
            expect([media.id, vi.mocked(HTMLMediaElement.prototype.play).mock.calls.length, paused, result.current.player.isPlaying]).toEqual([media.id, 0, true, false]);

            paused = false;
            act(() => { video.dispatchEvent(new Event('play')); });
            expect([media.id, pauses, paused, result.current.player.isPlaying]).toEqual([media.id, 1, false, true]);
            expect([video.volume, video.muted]).toEqual([1, false]);

            act(() => result.current.player.playIfWanted(video));
            expect([media.id, vi.mocked(HTMLMediaElement.prototype.play).mock.calls.length]).toEqual([media.id, 1]);
            vi.mocked(HTMLMediaElement.prototype.play).mockClear();
            unmount();
        }
    });

    it('takes a Pause from the browser, a media key or picture-in-picture as the listener pausing, so a later attach stays paused', async () => {
        const { result, video } = await play(film);
        act(() => { video.pause(); });
        expect(result.current.player.isPlaying).toBe(false);

        act(() => result.current.player.playIfWanted(video));
        expect(HTMLMediaElement.prototype.play).not.toHaveBeenCalled();
    });

    it('ignores the pause a removed element gives, so a new session or channel on a new element still plays', async () => {
        const { result, video } = await play(film);
        video.remove();
        act(() => { video.pause(); });
        expect(result.current.player.isPlaying).toBe(true);

        const next = document.createElement('video');
        document.body.appendChild(next);
        act(() => result.current.player.playIfWanted(next));
        expect(HTMLMediaElement.prototype.play).toHaveBeenCalledOnce();
    });

    it('ignores a play event an earlier pause has already overtaken', async () => {
        const { result, video } = await play(film);
        act(() => result.current.player.togglePlayPause());
        act(() => { video.dispatchEvent(new Event('play')); });
        expect(result.current.player.isPlaying).toBe(false);
    });

    it('shows Play when the browser blocks a start it asked for', async () => {
        const { result, video } = await play(film);
        paused = true;
        vi.mocked(HTMLMediaElement.prototype.play).mockImplementation(() => Promise.reject(new DOMException('blocked', 'NotAllowedError')));
        await act(async () => result.current.player.playIfWanted(video));
        expect(result.current.player.isPlaying).toBe(false);

        vi.mocked(HTMLMediaElement.prototype.play).mockImplementation(() => Promise.resolve());
        act(() => result.current.player.togglePlayPause());
        expect(result.current.player.isPlaying).toBe(true);
        expect(HTMLMediaElement.prototype.play).toHaveBeenCalledTimes(2);
    });

    it('shows Play when the stream it pressed Play on has failed, and says what failed rather than that autoplay was blocked', async () => {
        const errors = vi.spyOn(console, 'error').mockImplementation(() => { });
        const { result, video } = await play(film);
        paused = true;
        Object.defineProperty(video, 'error', { configurable: true, get: () => ({ code: 4 }) });
        Object.defineProperty(video, 'currentSrc', { configurable: true, get: () => 'https://example.test/film.m3u8' });
        vi.mocked(HTMLMediaElement.prototype.play).mockImplementation(() => Promise.reject(new DOMException('no source', 'NotSupportedError')));

        act(() => result.current.player.togglePlayPause());
        expect(result.current.player.isPlaying).toBe(false);
        act(() => result.current.player.togglePlayPause());
        await act(async () => { await Promise.resolve(); });

        expect(result.current.player.isPlaying).toBe(false);
        expect(errors).toHaveBeenCalledWith(expect.stringContaining('NotSupportedError'), expect.any(DOMException));
        expect(errors.mock.calls.flat().some(argument => String(argument).includes('Auto-play'))).toBe(false);
    });

    it('keeps the wish to play when play() fails while the stream address is still being worked out', async () => {
        const errors = vi.spyOn(console, 'error').mockImplementation(() => { });
        const { result, video } = await play(film);
        paused = true;
        Object.defineProperty(video, 'error', { configurable: true, get: () => ({ code: 4 }) });
        Object.defineProperty(video, 'currentSrc', { configurable: true, get: () => '' });
        vi.mocked(HTMLMediaElement.prototype.play).mockImplementation(() => Promise.reject(new DOMException('no source', 'NotSupportedError')));

        await act(async () => result.current.player.playIfWanted(video));

        expect(result.current.player.isPlaying).toBe(true);
        expect(errors).toHaveBeenCalledOnce();
    });

    it('plays a later Play from the browser after Pause on a film whose start was blocked once it had loaded', async () => {
        paused = true;
        const { result, video } = mount();
        Object.defineProperty(video, 'readyState', { configurable: true, get: () => HTMLMediaElement.HAVE_ENOUGH_DATA });
        await act(async () => result.current.player.playMedia(film));
        act(() => result.current.player.togglePlayPause());
        expect(result.current.player.isPlaying).toBe(false);

        paused = false;
        act(() => { video.dispatchEvent(new Event('play')); });
        expect([pauses, paused, result.current.player.isPlaying]).toEqual([1, false, true]);
    });

    it('plays what Next starts after Pause was pressed on a song still loading', async () => {
        const { result, video } = mount();
        paused = true;
        await act(async () => result.current.player.playQueue([track('1'), track('2')], 0));
        act(() => result.current.player.togglePlayPause());
        await act(async () => result.current.player.nextTrack());

        act(() => result.current.player.playIfWanted(video));
        expect(HTMLMediaElement.prototype.play).toHaveBeenCalledOnce();
        paused = false;
        act(() => { video.dispatchEvent(new Event('play')); });
        expect(result.current.player.isPlaying).toBe(true);
        expect(pauses).toBe(1);
    });

    it('keeps a song paused when it arrives after Pause while it loaded and Previous only went back to its start', async () => {
        for (const position of [0, 42]) {
            paused = true;
            pauses = 0;
            const { result, video, unmount } = mount();
            await act(async () => result.current.player.playQueue([track('1'), track('2')], position > 0 ? 1 : 0));
            act(() => result.current.player.togglePlayPause());
            let currentTime = position;
            Object.defineProperty(video, 'currentTime', { configurable: true, get: () => currentTime, set: (value: number) => { currentTime = value; } });
            act(() => result.current.player.previousTrack());
            expect([position, currentTime, result.current.player.queueIndex]).toEqual([position, 0, position > 0 ? 1 : 0]);

            act(() => result.current.player.playIfWanted(video));
            expect([position, vi.mocked(HTMLMediaElement.prototype.play).mock.calls.length, paused, result.current.player.isPlaying]).toEqual([position, 0, true, false]);
            unmount();
        }
    });

    it('ends the timer when the time runs out on a song Pause was pressed on while it loaded, as for a pause by hand: the song stays paused when it arrives and Play plays it at full volume', async () => {
        const { result, video } = mount();
        await act(async () => result.current.player.playQueue([track('1'), track('2')], 0));
        act(() => result.current.sleep.startSleepTimer(5));
        paused = true;
        act(() => result.current.player.togglePlayPause());
        expect(result.current.player.isPlaying).toBe(false);

        advance(5 * MINUTE);
        expect(result.current.sleep.sleepTimer).toBeNull();
        expect(vi.getTimerCount()).toBe(0);

        Object.defineProperty(video, 'readyState', { configurable: true, get: () => HTMLMediaElement.HAVE_ENOUGH_DATA });
        act(() => {
            video.dispatchEvent(new Event('canplay'));
            result.current.player.playIfWanted(video);
        });
        expect(HTMLMediaElement.prototype.play).not.toHaveBeenCalled();
        expect(paused).toBe(true);
        expect(result.current.player.isPlaying).toBe(false);

        act(() => result.current.player.togglePlayPause());
        expect(HTMLMediaElement.prototype.play).toHaveBeenCalledOnce();
        expect(video.volume).toBe(1);
        expect(video.muted).toBe(false);
        paused = false;
        act(() => { video.dispatchEvent(new Event('play')); });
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

    it('ends at once when the time runs out between two songs, as the natives do: shown paused, the next song never asked to play, without polling', async () => {
        const { result, video } = await playTwoSongs();
        act(() => result.current.sleep.startSleepTimer(5));
        paused = true;

        advance(5 * MINUTE);
        expect(result.current.sleep.sleepTimer).toBeNull();
        expect(result.current.player.isPlaying).toBe(false);
        expect(video.volume).toBe(0);
        expect(video.muted).toBe(true);
        expect(pauses).toBe(1);

        advance(10 * MINUTE);
        expect(vi.getTimerCount()).toBe(0);
        expect(pauses).toBe(1);

        act(() => result.current.player.playIfWanted(video));
        expect(HTMLMediaElement.prototype.play).not.toHaveBeenCalled();
        expect(pauses).toBe(1);
        expect(result.current.player.isPlaying).toBe(false);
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

    describe('after the time ran out between two songs', () => {
        const stopped = async (start = 0) => {
            const mounted = await playTwoSongs(3, start);
            act(() => mounted.result.current.sleep.startSleepTimer(5));
            paused = true;
            advance(5 * MINUTE);
            expect(mounted.result.current.player.isPlaying).toBe(false);
            expect(mounted.video.volume).toBe(0);
            expect(pauses).toBe(1);
            return mounted;
        };

        const startsAgain = (result: { current: { player: ReturnType<typeof usePlayer> } }, video: HTMLVideoElement) => {
            const asked = vi.mocked(HTMLMediaElement.prototype.play).mock.calls.length;
            act(() => result.current.player.playIfWanted(video));
            if (vi.mocked(HTMLMediaElement.prototype.play).mock.calls.length === asked) return;
            paused = false;
            act(() => { video.dispatchEvent(new Event('play')); });
        };

        it('plays what Next, Previous or a queue row starts at full volume, since the timer is over, as Android and iOS do', async () => {
            for (const pick of ['next', 'previous', 'row'] as const) {
                pauses = 0;
                const { result, video, unmount } = await stopped(pick === 'previous' ? 1 : 0);
                await act(async () => {
                    if (pick === 'next') result.current.player.nextTrack();
                    else if (pick === 'previous') result.current.player.previousTrack();
                    else result.current.player.jumpToQueueIndex(2);
                });
                expect([pick, result.current.sleep.sleepTimer]).toEqual([pick, null]);
                expect([pick, video.volume, video.muted]).toEqual([pick, 1, false]);

                startsAgain(result, video);
                expect([pick, pauses]).toEqual([pick, 1]);
                expect([pick, result.current.player.isPlaying]).toEqual([pick, true]);
                unmount();
            }
        });

        it('keeps the stop through a queue row that is not there, Next at the end of the queue and Previous back to the start of a song, which start nothing', async () => {
            const { result, video } = await stopped();
            act(() => result.current.player.jumpToQueueIndex(7));
            expect([video.volume, video.muted]).toEqual([0, true]);
            act(() => result.current.player.previousTrack());
            expect([result.current.player.queueIndex, video.volume, video.muted]).toEqual([0, 0, true]);

            await act(async () => result.current.player.jumpToQueueIndex(2));
            act(() => result.current.sleep.startSleepTimer(5));
            advance(5 * MINUTE);
            expect([video.volume, video.muted]).toEqual([0, true]);

            let position = 42;
            Object.defineProperty(video, 'currentTime', { configurable: true, get: () => position, set: (value: number) => { position = value; } });
            act(() => result.current.player.previousTrack());
            expect([result.current.player.queueIndex, position, video.volume, video.muted]).toEqual([2, 0, 0, true]);

            await act(async () => result.current.player.nextTrack());
            expect([video.volume, video.muted]).toEqual([0, true]);

            startsAgain(result, video);
            expect(paused).toBe(true);
            expect(result.current.player.isPlaying).toBe(false);
        });

        it('keeps the stop when the slider moves', async () => {
            const { result, video } = await stopped();
            act(() => result.current.player.setVolume(0.7));
            expect(video.volume).toBe(0);

            startsAgain(result, video);
            expect(pauses).toBe(1);
            expect(paused).toBe(true);
            expect(video.volume).toBe(0);

            act(() => result.current.player.togglePlayPause());
            expect(video.volume).toBeCloseTo(0.7);
        });

        it('shows Play, and one press plays the song that was loading at full volume', async () => {
            const { result, video } = await stopped();
            act(() => result.current.player.togglePlayPause());
            expect(video.volume).toBe(1);
            expect(video.muted).toBe(false);

            startsAgain(result, video);
            expect(pauses).toBe(1);
            expect(result.current.player.isPlaying).toBe(true);
            expect(video.volume).toBe(1);
        });

        it('keeps a station that is still tuning in paused, and plays it on Play', async () => {
            const { result, video } = await play(station);
            act(() => result.current.sleep.startSleepTimer(5));
            paused = true;
            advance(5 * MINUTE);
            expect(result.current.player.isPlaying).toBe(false);
            expect(result.current.sleep.sleepTimer).toBeNull();

            startsAgain(result, video);
            expect(result.current.player.isPlaying).toBe(false);

            act(() => result.current.player.togglePlayPause());
            startsAgain(result, video);
            expect(result.current.player.isPlaying).toBe(true);
            expect(video.volume).toBe(1);
        });

        it('plays a new album started after the stop', async () => {
            const { result, video } = await stopped();
            await act(async () => result.current.player.playQueue([track('9')], 0));
            expect(result.current.sleep.sleepTimer).toBeNull();

            startsAgain(result, video);
            expect(pauses).toBe(1);
            expect(result.current.player.currentMedia?.id).toBe('9');
            expect(result.current.player.isPlaying).toBe(true);
            expect(video.volume).toBe(1);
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

        it('plays what Next starts at full volume once the fade has ended', async () => {
            const { result, video } = await fading();
            advance(SLEEP_FADE_MS / 2);
            expect(pauses).toBe(1);
            expect(result.current.sleep.sleepTimer).toBeNull();

            await act(async () => result.current.player.nextTrack());
            expect(video.volume).toBe(1);
            paused = false;
            act(() => { video.dispatchEvent(new Event('play')); });
            expect(pauses).toBe(1);
            expect(result.current.player.isPlaying).toBe(true);
            expect(result.current.player.currentMedia?.id).toBe('2');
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

            advance(MINUTE);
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

    it('plays on Play after a stop between songs where nothing ever loaded', async () => {
        const { result, video } = await playTwoSongs();
        act(() => result.current.sleep.startSleepTimer(5));
        paused = true;
        advance(5 * MINUTE);
        expect(video.volume).toBe(0);
        expect(pauses).toBe(1);

        act(() => result.current.player.togglePlayPause());
        expect(video.volume).toBe(1);
        paused = false;
        act(() => { video.dispatchEvent(new Event('play')); });
        expect(pauses).toBe(1);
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

        advance(MINUTE);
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
            mutedAtPause = [];
            const { result, video, unmount } = await play(media);
            act(() => result.current.sleep.startSleepTimer(15));

            advance(15 * MINUTE + SLEEP_FADE_MS / 2);
            expect(video.volume).toBeCloseTo(0.5);
            expect(result.current.sleep.sleepTimer).not.toBeNull();

            advance(SLEEP_FADE_MS / 2);
            expect(pauses).toBe(1);
            expect(mutedAtPause).toEqual([false]);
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

    it('follows the minutes picked in another tab of this browser', () => {
        const { result } = mount();
        localStorage.setItem('audio_last_sleep_minutes', '60');
        act(() => { window.dispatchEvent(new StorageEvent('storage', { key: 'audio_last_sleep_minutes', newValue: '60', storageArea: localStorage })); });
        expect(result.current.sleep.lastMinutes).toBe(60);

        localStorage.setItem('audio_last_sleep_minutes', '90');
        act(() => { window.dispatchEvent(new StorageEvent('storage', { key: 'audio_quality_preference', storageArea: localStorage })); });
        act(() => { window.dispatchEvent(new StorageEvent('storage', { key: 'audio_last_sleep_minutes', storageArea: sessionStorage })); });
        expect(result.current.sleep.lastMinutes).toBe(60);

        localStorage.clear();
        act(() => { window.dispatchEvent(new StorageEvent('storage', { key: null, storageArea: localStorage })); });
        expect(result.current.sleep.lastMinutes).toBe(30);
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

const graph = { gains: [] as FakeGain[], sources: [] as HTMLMediaElement[], filters: 0, contexts: 0, resumes: 0, state: 'running' as string };

class FakeAudioContext {
    state = graph.state;
    currentTime = 0;
    destination = new FakeNode();
    constructor() { graph.contexts += 1; }
    createGain() {
        const gain = new FakeGain();
        gain.gain.followsRamps = graph.gains.length === 1;
        graph.gains.push(gain);
        return gain;
    }
    createAnalyser() { return Object.assign(new FakeNode(), { fftSize: 0, smoothingTimeConstant: 0 }); }
    createBiquadFilter() { graph.filters += 1; return Object.assign(new FakeNode(), { type: '', frequency: new FakeParam(), gain: new FakeParam(), Q: new FakeParam() }); }
    createMediaElementSource(element: HTMLMediaElement) { graph.sources.push(element); return Object.assign(new FakeNode(), { mediaElement: element }); }
    resume() { graph.resumes += 1; return Promise.resolve(); }
}

describe('the sleep timer in the Web Audio graph', () => {
    let position = 0;

    beforeEach(() => {
        graph.gains = [];
        graph.sources = [];
        graph.filters = 0;
        graph.contexts = 0;
        graph.resumes = 0;
        graph.state = 'running';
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
        expect(video.muted).toBe(false);
        expect(mutedAtPause).toEqual([false]);
        expect(video.volume).toBeCloseTo(0.6);

        act(() => result.current.player.togglePlayPause());
        expect(sleepGain().gain.value).toBe(1);
        expect(video.muted).toBe(false);
    });

    it('resumes a suspended context on every play by the listener and on the element starting, so iOS never plays the graph silent', async () => {
        graph.state = 'suspended';
        const handlers = new Map<string, () => void>();
        Object.defineProperty(navigator, 'mediaSession', {
            configurable: true,
            value: {
                metadata: null,
                playbackState: 'none',
                setActionHandler: (name: string, handler: (() => void) | null) => {
                    if (handler) handlers.set(name, handler);
                    else handlers.delete(name);
                },
                setPositionState: () => { },
            },
        });
        vi.stubGlobal('MediaMetadata', class { constructor(readonly init: object) { } });
        try {
            const mounted = mount();
            const resumedBy = async (start: () => void) => {
                graph.resumes = 0;
                await act(async () => start());
                return graph.resumes;
            };
            const player = () => mounted.result.current.player;

            expect(await resumedBy(() => player().playQueue([track('1'), track('2')], 0))).toBeGreaterThan(0);
            expect(graph.contexts).toBe(1);
            act(() => { mounted.video.dispatchEvent(new Event('play')); });

            act(() => player().togglePlayPause());
            expect(player().isPlaying).toBe(false);
            expect(await resumedBy(() => player().togglePlayPause())).toBeGreaterThan(0);

            paused = false;
            expect(await resumedBy(() => mounted.video.dispatchEvent(new Event('play')))).toBeGreaterThan(0);

            act(() => player().togglePlayPause());
            const lockScreenPlay = handlers.get('play');
            if (!lockScreenPlay) throw new Error('no play handler');
            expect(await resumedBy(lockScreenPlay)).toBeGreaterThan(0);

            expect(await resumedBy(() => player().startRadio({ seedKind: 'Artist', seedArtistId: 'a' }, 'Radio', [track('8')]))).toBeGreaterThan(0);
            expect(graph.contexts).toBe(1);
        } finally {
            Reflect.deleteProperty(navigator, 'mediaSession');
        }
    });

    it('resumes a context WebKit has interrupted, as after a phone call, and leaves a closed one alone', async () => {
        graph.state = 'interrupted';
        const mounted = mount();
        graph.resumes = 0;
        await act(async () => mounted.result.current.player.playQueue([track('1')], 0));
        expect(graph.resumes).toBeGreaterThan(0);
        mounted.unmount();

        graph.state = 'closed';
        graph.contexts = 0;
        const closed = mount();
        graph.resumes = 0;
        await act(async () => closed.result.current.player.playQueue([track('1')], 0));
        expect(graph.contexts).toBe(1);
        expect(graph.resumes).toBe(0);
    });

    it('leaves a podcast episode and a station out of the graph, since iOS Safari can stop Web Audio when the phone locks, and fades and mutes their elements', async () => {
        for (const media of [episode, station]) {
            paused = false;
            pauses = 0;
            mutedAtPause = [];
            const { result, video, unmount } = await play(media);
            await act(async () => { await Promise.resolve(); });
            expect([media.id, graph.sources]).toEqual([media.id, []]);
            expect(graph.contexts).toBe(0);
            act(() => result.current.sleep.startSleepTimer(5));

            advance(5 * MINUTE + SLEEP_FADE_MS / 2);
            expect(video.volume).toBeCloseTo(0.5);

            advance(SLEEP_FADE_MS / 2);
            expect(pauses).toBe(1);
            expect(mutedAtPause).toEqual([false]);
            expect(video.muted).toBe(true);

            act(() => result.current.player.togglePlayPause());
            expect(video.volume).toBe(1);
            expect(video.muted).toBe(false);
            unmount();
        }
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
