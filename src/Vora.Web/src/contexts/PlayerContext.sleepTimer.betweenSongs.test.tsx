import { afterEach, beforeEach, describe, it, expect, vi } from 'vitest';
import { act, cleanup, render } from '@testing-library/react';
import { useEffect } from 'react';
import { PlayerProvider } from './PlayerContext';
import { usePlayer, type PlayableMedia, type PlayerContextType } from './usePlayer';
import { SLEEP_FADE_MS, useSleepTimer, type SleepTimerContextType } from './useSleepTimer';
import LiveRadioPlayer from '../components/Player/LiveRadioPlayer';

interface StreamCommand { sessionId: string; command: string; message?: string }

const services = vi.hoisted(() => {
    const resolved = () => Promise.resolve(undefined);
    const state: { streamCommand: ((payload: StreamCommand) => void) | null } = { streamCommand: null };
    return Object.assign(state, { resolved, proxy: () => new Proxy({}, { get: () => resolved }) });
});

vi.mock('../api/Music/musicService', () => ({
    musicService: new Proxy({}, {
        get: (_target, prop) => prop === 'resolveTrackStream'
            ? (id: string) => Promise.resolve({ url: `https://example.test/${id}.mp3`, quality: null })
            : services.resolved,
    }),
}));
vi.mock('../api/Streaming/streamingService', () => ({ streamingService: services.proxy() }));
vi.mock('../api/Iptv/iptvClientService', () => ({ iptvClientService: services.proxy() }));
vi.mock('../api/Iptv/timeshiftService', () => ({ timeshiftService: services.proxy() }));
vi.mock('../api/Iptv/passthroughService', () => ({ passthroughService: services.proxy() }));
vi.mock('../api/Podcasts/podcastService', () => ({
    podcastService: new Proxy({}, {
        get: (_target, prop) => prop === 'resolveEpisodeAudio'
            ? () => Promise.resolve('https://host.example.test/episode.mp3')
            : services.resolved,
    }),
}));
vi.mock('../components/Player/useLivePermissions', () => ({ useLivePermissions: () => ({ canTimeshift: false, canRecord: false }) }));
vi.mock('../hooks/useSignalREvent', () => ({
    useSignalREvent: (name: string, handler: (payload: StreamCommand) => void) => {
        if (name === 'StreamCommandReceived') services.streamCommand = handler;
    },
}));
vi.mock('../dialogs', () => ({
    useDialog: () => ({ alert: services.resolved, confirm: () => Promise.resolve(true), prompt: () => Promise.resolve(null) }),
}));

const MINUTE = 60_000;
const track = (id: string): PlayableMedia => ({ id, title: `Track ${id}`, streamUrl: '', playbackContextType: 'Music', sessionId: 'session-1' });
const episode: PlayableMedia = { id: 'ep-1', title: 'Episode', streamUrl: 'https://tracker.example.test/episode.mp3', playbackContextType: 'Podcast' };

let paused = true;
let pauses = 0;
let volumesAtPlay: number[] = [];

const latest: { player: PlayerContextType | null; sleep: SleepTimerContextType | null } = { player: null, sleep: null };

function Probe() {
    const player = usePlayer();
    const sleep = useSleepTimer();
    useEffect(() => {
        latest.player = player;
        latest.sleep = sleep;
    });
    return null;
}

const player = () => {
    if (!latest.player) throw new Error('no player');
    return latest.player;
};

const sleep = () => {
    if (!latest.sleep) throw new Error('no sleep timer');
    return latest.sleep;
};

const element = () => {
    const video = player().videoRef.current;
    if (!video) throw new Error('no element');
    return video;
};

const flush = () => act(async () => { await Promise.resolve(); });

const loads = async () => {
    await act(async () => { element().dispatchEvent(new Event('loadedmetadata')); });
};

const songEnds = async () => {
    await act(async () => {
        const video = element();
        paused = true;
        video.dispatchEvent(new Event('pause'));
        video.dispatchEvent(new Event('ended'));
    });
    await flush();
};

const advance = (ms: number) => act(() => { vi.advanceTimersByTime(ms); });

const timeRunsOutBetweenSongs = async () => {
    render(<PlayerProvider><Probe /><LiveRadioPlayer /></PlayerProvider>);
    await act(async () => player().playQueue([track('1'), track('2')], 0));
    await flush();
    await loads();
    expect(player().isPlaying).toBe(true);
    expect(paused).toBe(false);

    act(() => sleep().startSleepTimer(5));
    advance(5 * MINUTE - SLEEP_FADE_MS);
    await songEnds();
    expect(player().currentMedia?.id).toBe('2');
    expect(element().getAttribute('src')).toBe('https://example.test/2.mp3');
    expect(player().isPlaying).toBe(true);

    advance(SLEEP_FADE_MS);
    expect(element().volume).toBe(0);
    expect(element().muted).toBe(true);
    expect(sleep().sleepTimer).toBeNull();
    expect(player().isPlaying).toBe(false);
    expect(pauses).toBe(1);
};

beforeEach(() => {
    vi.useFakeTimers();
    localStorage.clear();
    paused = true;
    pauses = 0;
    volumesAtPlay = [];
    latest.player = null;
    services.streamCommand = null;
    latest.sleep = null;
    vi.spyOn(HTMLMediaElement.prototype, 'load').mockImplementation(() => { });
    vi.spyOn(HTMLMediaElement.prototype, 'paused', 'get').mockImplementation(() => paused);
    vi.spyOn(HTMLMediaElement.prototype, 'play').mockImplementation(function (this: HTMLMediaElement) {
        volumesAtPlay.push(this.volume);
        if (paused) {
            paused = false;
            this.dispatchEvent(new Event('play'));
        }
        return Promise.resolve();
    });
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

describe('the sleep timer running out between two songs, through the real player', () => {
    it('ends as a stop: the next song never asks to play when it loads, however often, and one Play plays it at full volume', async () => {
        await timeRunsOutBetweenSongs();
        const played = volumesAtPlay.length;

        await loads();
        expect(volumesAtPlay).toHaveLength(played);
        expect(paused).toBe(true);
        expect(pauses).toBe(1);
        expect(player().isPlaying).toBe(false);
        expect(sleep().sleepTimer).toBeNull();
        expect(element().volume).toBe(0);

        await loads();
        expect(volumesAtPlay).toHaveLength(played);
        expect(paused).toBe(true);
        expect(pauses).toBe(1);

        act(() => player().togglePlayPause());
        expect(volumesAtPlay.at(-1)).toBe(1);
        expect(element().volume).toBe(1);
        expect(paused).toBe(false);
        expect(player().isPlaying).toBe(true);
    });

    it('keeps a song that loads much later paused, and silent until then', async () => {
        await timeRunsOutBetweenSongs();
        advance(MINUTE);
        expect(player().isPlaying).toBe(false);
        expect(element().volume).toBe(0);

        advance(5_000);
        const played = volumesAtPlay.length;
        await loads();
        expect(volumesAtPlay).toHaveLength(played);
        expect(paused).toBe(true);
        expect(player().isPlaying).toBe(false);
        expect(element().volume).toBe(0);
    });

    it('plays the next song at full volume on one press of Play, before it has loaded', async () => {
        await timeRunsOutBetweenSongs();
        act(() => player().togglePlayPause());
        expect(element().volume).toBe(1);
        expect(element().muted).toBe(false);
        expect(paused).toBe(false);
        expect(player().isPlaying).toBe(true);

        await loads();
        expect(paused).toBe(false);
        expect(pauses).toBe(1);
        expect(player().isPlaying).toBe(true);
    });

    it('keeps a podcast that falls back to its host after the stop from asking to play, and silent', async () => {
        render(<PlayerProvider><Probe /><LiveRadioPlayer /></PlayerProvider>);
        await act(async () => player().playMedia(episode));
        await loads();
        expect(paused).toBe(false);
        act(() => sleep().startSleepTimer(5));
        advance(5 * MINUTE + SLEEP_FADE_MS);
        expect(pauses).toBe(1);
        expect(player().isPlaying).toBe(false);
        expect(element().muted).toBe(true);

        await act(async () => { element().dispatchEvent(new Event('error')); });
        await flush();
        expect(element().getAttribute('src')).toBe('https://host.example.test/episode.mp3');
        const played = volumesAtPlay.length;
        await loads();
        expect(volumesAtPlay).toHaveLength(played);
        expect(paused).toBe(true);
        expect(element().muted).toBe(true);
        expect(player().isPlaying).toBe(false);

        act(() => player().togglePlayPause());
        expect(paused).toBe(false);
        expect(element().volume).toBe(1);
        expect(element().muted).toBe(false);
    });

    const endsDuringTheFade = async () => {
        render(<PlayerProvider><Probe /><LiveRadioPlayer /></PlayerProvider>);
        await act(async () => player().playQueue([track('1'), track('2')], 0));
        await flush();
        await loads();
        act(() => sleep().startSleepTimer(5));
        advance(5 * MINUTE + SLEEP_FADE_MS / 2);
        expect(element().volume).toBeCloseTo(0.5);
        await songEnds();
        expect(player().currentMedia?.id).toBe('2');
        expect(player().isPlaying).toBe(true);
    };

    it('takes Pause during the fade, with the next song still loading, as a stop', async () => {
        await endsDuringTheFade();
        act(() => player().togglePlayPause());
        expect(sleep().sleepTimer).toBeNull();
        expect(player().isPlaying).toBe(false);

        const played = volumesAtPlay.length;
        await loads();
        expect(volumesAtPlay).toHaveLength(played);
        expect(paused).toBe(true);
        expect(player().isPlaying).toBe(false);
        expect([element().volume, element().muted]).toEqual([0, true]);
    });

    it('takes the lock screen Pause and Stop during the fade, between songs, as a stop too', async () => {
        for (const action of ['pause', 'stop'] as const) {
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
            paused = true;
            volumesAtPlay = [];
            await endsDuringTheFade();
            const press = handlers.get(action);
            if (!press) throw new Error(`no ${action} handler`);
            act(() => press());
            expect([action, player().isPlaying]).toEqual([action, false]);

            const played = volumesAtPlay.length;
            await loads();
            expect([action, volumesAtPlay.length, paused]).toEqual([action, played, true]);
            cleanup();
            vi.unstubAllGlobals();
            Reflect.deleteProperty(navigator, 'mediaSession');
        }
    });

    it('stays paused and silent when the stream attaches again, until Play', async () => {
        await timeRunsOutBetweenSongs();
        const played = volumesAtPlay.length;
        await loads();
        expect(paused).toBe(true);

        await loads();
        expect(volumesAtPlay).toHaveLength(played);
        expect(paused).toBe(true);
        expect(player().isPlaying).toBe(false);

        act(() => player().togglePlayPause());
        await loads();
        expect(paused).toBe(false);
        expect(element().volume).toBe(1);
        expect(player().isPlaying).toBe(true);
    });

    it('keeps a timer picked during the stop when the stuck song then loads, and plays at full volume on Play', async () => {
        await timeRunsOutBetweenSongs();
        expect(player().isPlaying).toBe(false);

        act(() => sleep().startSleepTimer(15));
        expect(element().volume).toBe(0);
        const played = volumesAtPlay.length;
        await loads();
        expect(volumesAtPlay).toHaveLength(played);
        expect(paused).toBe(true);
        expect(player().isPlaying).toBe(false);
        expect(sleep().sleepTimer).toMatchObject({ kind: 'duration', minutes: 15 });

        act(() => player().togglePlayPause());
        expect(volumesAtPlay.at(-1)).toBe(1);
        expect(paused).toBe(false);
        expect(element().volume).toBe(1);
        expect(player().isPlaying).toBe(true);
        expect(sleep().sleepTimer).toMatchObject({ kind: 'duration', minutes: 15 });
    });

    it('takes the admin Pause and Play the same way as the screen: Pause leaves the stop as it is, Play plays at full volume', async () => {
        await timeRunsOutBetweenSongs();
        expect(services.streamCommand).not.toBeNull();

        act(() => services.streamCommand?.({ sessionId: 'session-1', command: 'pause' }));
        expect(sleep().sleepTimer).toBeNull();
        expect(player().isPlaying).toBe(false);
        await loads();
        expect(paused).toBe(true);
        expect(element().volume).toBe(0);

        act(() => services.streamCommand?.({ sessionId: 'session-1', command: 'play' }));
        await loads();
        expect(paused).toBe(false);
        expect(element().volume).toBe(1);
        expect(player().isPlaying).toBe(true);
    });

    it('keeps the stop through a profile switch, since the player plays on, until Play', async () => {
        await timeRunsOutBetweenSongs();
        await loads();
        expect(paused).toBe(true);

        act(() => { window.dispatchEvent(new StorageEvent('storage', { key: null })); });
        await loads();
        expect(paused).toBe(true);
        expect(element().muted).toBe(true);

        act(() => player().togglePlayPause());
        expect(element().volume).toBe(1);
        expect(element().muted).toBe(false);
        await loads();
        expect(paused).toBe(false);
    });
});
