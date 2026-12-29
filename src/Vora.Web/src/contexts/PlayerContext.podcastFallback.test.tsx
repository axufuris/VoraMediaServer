import { afterEach, beforeEach, describe, it, expect, vi } from 'vitest';
import { act, cleanup, render, screen } from '@testing-library/react';
import { useEffect } from 'react';
import { PlayerProvider } from './PlayerContext';
import { usePlayer, type PlayableMedia, type PlayerContextType } from './usePlayer';
import { SLEEP_FADE_MS, useSleepTimer, type SleepTimerContextType } from './useSleepTimer';
import LiveRadioPlayer from '../components/Player/LiveRadioPlayer';

const lookups = vi.hoisted(() => {
    const resolved = () => Promise.resolve(undefined);
    const state: { pending: { resolve: (url: string) => void; reject: (error: Error) => void } | null } = { pending: null };
    return Object.assign(state, { resolved, proxy: () => new Proxy({}, { get: () => resolved }) });
});

vi.mock('../api/Music/musicService', () => ({ musicService: lookups.proxy() }));
vi.mock('../api/Streaming/streamingService', () => ({ streamingService: lookups.proxy() }));
vi.mock('../api/Iptv/iptvClientService', () => ({ iptvClientService: lookups.proxy() }));
vi.mock('../api/Iptv/timeshiftService', () => ({ timeshiftService: lookups.proxy() }));
vi.mock('../api/Iptv/passthroughService', () => ({ passthroughService: lookups.proxy() }));
vi.mock('../api/Podcasts/podcastService', () => ({
    podcastService: new Proxy({}, {
        get: (_target, prop) => prop === 'resolveEpisodeAudio'
            ? () => new Promise<string>((resolve, reject) => { lookups.pending = { resolve, reject }; })
            : lookups.resolved,
    }),
}));
vi.mock('../components/Player/useLivePermissions', () => ({ useLivePermissions: () => ({ canTimeshift: false, canRecord: false }) }));
vi.mock('../hooks/useSignalREvent', () => ({ useSignalREvent: () => { } }));
vi.mock('../dialogs', () => ({
    useDialog: () => ({ alert: lookups.resolved, confirm: () => Promise.resolve(true), prompt: () => Promise.resolve(null) }),
}));

const FEED = 'https://tracker.example.test/episode.mp3';
const HOST = 'https://host.example.test/episode.mp3';
const ERROR = /This episode could not be played/;
const episode: PlayableMedia = { id: 'ep-1', title: 'Episode', streamUrl: FEED, playbackContextType: 'Podcast' };
const nextEpisode: PlayableMedia = { id: 'ep-2', title: 'Next episode', streamUrl: 'https://tracker.example.test/next.mp3', playbackContextType: 'Podcast' };

let paused = true;
let plays = 0;
let failedAddress: string | null = null;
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

const sleepTimer = () => {
    if (!latest.sleep) throw new Error('no sleep timer');
    return latest.sleep;
};

const element = () => {
    const video = player().videoRef.current;
    if (!video) throw new Error('no element');
    return video;
};

const settle = () => act(async () => { await new Promise(resolve => setTimeout(resolve, 0)); });

const press = async () => {
    act(() => player().togglePlayPause());
    await settle();
};

const addressFails = async () => {
    const video = element();
    failedAddress = video.getAttribute('src');
    await act(async () => { video.dispatchEvent(new Event('error')); });
    await settle();
};

const hostAnswers = async (url: string) => {
    const lookup = lookups.pending;
    if (!lookup) throw new Error('no address lookup');
    await act(async () => lookup.resolve(url));
    await settle();
};

const loads = async () => {
    await act(async () => { element().dispatchEvent(new Event('loadedmetadata')); });
    await settle();
};

const startPausedThenFail = async () => {
    render(<PlayerProvider><Probe /><LiveRadioPlayer /></PlayerProvider>);
    await act(async () => player().playMedia(episode));
    const video = element();
    Object.defineProperty(video, 'error', { configurable: true, get: () => failedAddress !== null && video.getAttribute('src') === failedAddress ? { code: 4 } : null });
    Object.defineProperty(video, 'currentSrc', { configurable: true, get: () => video.getAttribute('src') ?? '' });
    expect(player().isPlaying).toBe(true);

    await press();
    expect(player().isPlaying).toBe(false);

    await addressFails();
    expect(lookups.pending).not.toBeNull();
};

beforeEach(() => {
    localStorage.clear();
    paused = true;
    plays = 0;
    failedAddress = null;
    latest.player = null;
    latest.sleep = null;
    lookups.pending = null;
    vi.spyOn(console, 'error').mockImplementation(() => { });
    vi.spyOn(HTMLMediaElement.prototype, 'load').mockImplementation(() => { });
    vi.spyOn(HTMLMediaElement.prototype, 'paused', 'get').mockImplementation(() => paused);
    vi.spyOn(HTMLMediaElement.prototype, 'play').mockImplementation(function (this: HTMLMediaElement) {
        plays += 1;
        if (this.error) return Promise.reject(new DOMException('Failed to load because no supported source was found.', 'NotSupportedError'));
        if (paused) {
            paused = false;
            this.dispatchEvent(new Event('play'));
        }
        return Promise.resolve();
    });
    vi.spyOn(HTMLMediaElement.prototype, 'pause').mockImplementation(function (this: HTMLMediaElement) {
        if (paused) return;
        paused = true;
        this.dispatchEvent(new Event('pause'));
    });
});

afterEach(() => {
    vi.useRealTimers();
    cleanup();
    vi.restoreAllMocks();
});

describe('an episode falling back to its host, paused while it loaded', () => {
    it('keeps a Play pressed while the host address is looked up, and plays the host address when it loads', async () => {
        await startPausedThenFail();

        await press();
        expect(plays).toBe(1);
        expect(paused).toBe(true);
        expect(player().isPlaying).toBe(true);

        await hostAnswers(HOST);
        expect(element().getAttribute('src')).toBe(HOST);
        await loads();
        expect(plays).toBe(2);
        expect(paused).toBe(false);
        expect(player().isPlaying).toBe(true);
        expect(screen.queryByText(ERROR)).toBeNull();
    });

    it('holds a Pause pressed after that Play, while the address is still being looked up', async () => {
        await startPausedThenFail();
        await press();
        await press();
        expect(player().isPlaying).toBe(false);

        await hostAnswers(HOST);
        await loads();
        expect(plays).toBe(1);
        expect(paused).toBe(true);
        expect(player().isPlaying).toBe(false);
    });

    it('shows Play with the error when the host address fails too, and keeps showing it on the next Play', async () => {
        await startPausedThenFail();
        await press();
        expect(player().isPlaying).toBe(true);

        await hostAnswers(HOST);
        await addressFails();
        expect(player().isPlaying).toBe(false);
        expect((await screen.findAllByText(ERROR)).length).toBeGreaterThan(0);

        await press();
        expect(player().isPlaying).toBe(false);
        expect(paused).toBe(true);
    });

    it('pauses the host address when it fails while playing, so the bar shows Play and the element has stopped', async () => {
        await startPausedThenFail();
        await press();
        await hostAnswers(HOST);
        await loads();
        expect([paused, player().isPlaying]).toEqual([false, true]);

        await addressFails();
        expect(paused).toBe(true);
        expect(player().isPlaying).toBe(false);
        expect((await screen.findAllByText(ERROR)).length).toBeGreaterThan(0);
    });

    it('shows Play with the error when the server cannot find the host address either', async () => {
        await startPausedThenFail();
        await press();
        expect(player().isPlaying).toBe(true);

        const lookup = lookups.pending;
        if (!lookup) throw new Error('no address lookup');
        await act(async () => lookup.reject(new Error('502')));
        await settle();
        expect(player().isPlaying).toBe(false);
        expect((await screen.findAllByText(ERROR)).length).toBeGreaterThan(0);
    });

    it('ends a sleep timer that runs out while the host address is looked up after a Play, so the host address stays paused when it loads and the next Play plays it at full volume', async () => {
        await startPausedThenFail();
        await press();
        expect(player().isPlaying).toBe(true);
        expect(paused).toBe(true);

        vi.useFakeTimers({ toFake: ['setTimeout', 'clearTimeout', 'setInterval', 'clearInterval', 'Date'] });
        act(() => sleepTimer().startSleepTimer(5));
        act(() => { vi.advanceTimersByTime(5 * 60_000 + SLEEP_FADE_MS); });
        vi.useRealTimers();
        expect(sleepTimer().sleepTimer).toBeNull();
        expect(player().isPlaying).toBe(false);

        await hostAnswers(HOST);
        expect(element().getAttribute('src')).toBe(HOST);
        await loads();
        expect(plays).toBe(1);
        expect(paused).toBe(true);
        expect(player().isPlaying).toBe(false);

        await press();
        expect(plays).toBe(2);
        expect(paused).toBe(false);
        expect(player().isPlaying).toBe(true);
        expect([element().volume, element().muted]).toEqual([player().volume, false]);
        expect(screen.queryByText(ERROR)).toBeNull();
    });
});

describe('an episode left while its host address is looked up', () => {
    it('lets go of the Play it held, so a Play on the next episode whose address fails shows Play again', async () => {
        await startPausedThenFail();
        const lookup = lookups.pending;

        await act(async () => player().playMedia(nextEpisode));
        await settle();
        expect(element().getAttribute('src')).toBe(nextEpisode.streamUrl);
        expect(player().isPlaying).toBe(true);
        await press();
        expect(player().isPlaying).toBe(false);

        failedAddress = nextEpisode.streamUrl;
        await press();
        expect(lookups.pending).toBe(lookup);
        expect(paused).toBe(true);
        expect(player().isPlaying).toBe(false);
    });
});
