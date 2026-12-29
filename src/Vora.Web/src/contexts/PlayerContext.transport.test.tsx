import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { act, renderHook } from '@testing-library/react';
import type { ReactNode } from 'react';
import { PlayerProvider } from './PlayerContext';
import { usePlayer, usePlayerTime, type PlayableMedia } from './usePlayer';
import { usePlaybackTransportHost } from './usePlaybackTransport';
import { EngineEventHub, type PlaybackTransport } from '../components/Player/engine/PlaybackEngine';
import { streamingService } from '../api/Streaming/streamingService';

const resolved = () => Promise.resolve(undefined);

vi.mock('../api/Music/musicService', () => ({
    musicService: new Proxy({}, { get: () => resolved }),
}));

vi.mock('../api/Streaming/streamingService', () => ({
    streamingService: {
        pingSession: vi.fn(() => Promise.resolve()),
        stopSession: vi.fn(() => Promise.resolve()),
        startSession: vi.fn(() => Promise.resolve({ sessionId: 'session-2', streamUrl: '/api/streaming/play/session-2?t=x' })),
    },
}));

vi.mock('../hooks/useSignalREvent', () => ({ useSignalREvent: () => { } }));

vi.mock('../dialogs', () => ({
    useDialog: () => ({ alert: resolved, confirm: () => Promise.resolve(true), prompt: () => Promise.resolve(null) }),
}));

const wrapper = ({ children }: { children: ReactNode }) => <PlayerProvider>{children}</PlayerProvider>;

const episode: PlayableMedia = { id: 'episode', title: 'Episode', streamUrl: '/api/streaming/play/session-1?t=x', sessionId: 'session-1', strategy: 'DirectPlay' };

function fakeTransport() {
    const events = new EngineEventHub();
    const playback = { position: 42, duration: 1200, paused: false, waiting: false };
    const transport: PlaybackTransport = {
        play: vi.fn(),
        pause: vi.fn(),
        seek: vi.fn(),
        snapshot: () => ({ ...playback }),
        stop: vi.fn(() => Promise.resolve()),
        on: handler => events.add(handler),
    };
    return { transport, events, playback };
}

function renderPlayer() {
    return renderHook(() => ({ player: usePlayer(), time: usePlayerTime(), host: usePlaybackTransportHost() }), { wrapper });
}

beforeEach(() => {
    vi.spyOn(HTMLMediaElement.prototype, 'load').mockImplementation(() => { });
    vi.spyOn(HTMLMediaElement.prototype, 'play').mockImplementation(() => Promise.resolve());
    vi.spyOn(HTMLMediaElement.prototype, 'pause').mockImplementation(() => { });
    vi.useFakeTimers();
    vi.mocked(streamingService.pingSession).mockClear();
    vi.mocked(streamingService.stopSession).mockClear();
});

afterEach(() => {
    vi.useRealTimers();
    vi.restoreAllMocks();
});

describe('a player engine that is not the <video> element', () => {
    it('is pinged every ten seconds with the position it reports', () => {
        const { result } = renderPlayer();
        const { transport, playback } = fakeTransport();
        act(() => { result.current.host.attachTransport(transport); });
        act(() => result.current.player.playMedia(episode));

        act(() => { vi.advanceTimersByTime(9_999); });
        expect(streamingService.pingSession).not.toHaveBeenCalled();

        act(() => { vi.advanceTimersByTime(1); });
        expect(streamingService.pingSession).toHaveBeenLastCalledWith('session-1', 42, 1200, false, undefined);

        playback.position = 52;
        playback.paused = true;
        act(() => { vi.advanceTimersByTime(10_000); });
        expect(streamingService.pingSession).toHaveBeenCalledTimes(2);
        expect(streamingService.pingSession).toHaveBeenLastCalledWith('session-1', 52, 1200, true, undefined);
    });

    it('is pinged as paused while it waits for the stream, and the chrome still shows it playing', () => {
        const { result } = renderPlayer();
        const { transport, events, playback } = fakeTransport();
        act(() => { result.current.host.attachTransport(transport); });
        act(() => result.current.player.playMedia(episode));
        act(() => events.emit({ type: 'paused', paused: false }));

        playback.waiting = true;
        act(() => { vi.advanceTimersByTime(10_000); });

        expect(streamingService.pingSession).toHaveBeenLastCalledWith('session-1', 42, 1200, true, undefined);
        expect(result.current.player.isPlaying).toBe(true);
        act(() => result.current.player.togglePlayPause());
        expect(transport.pause).toHaveBeenCalled();

        playback.waiting = false;
        act(() => { vi.advanceTimersByTime(10_000); });

        expect(streamingService.pingSession).toHaveBeenLastCalledWith('session-1', 42, 1200, false, undefined);
    });

    it('tells the server on close that a video waiting for the stream was not playing', async () => {
        const { result } = renderPlayer();
        const { transport, playback } = fakeTransport();
        playback.waiting = true;
        act(() => { result.current.host.attachTransport(transport); });
        act(() => result.current.player.playMedia(episode));

        await act(() => result.current.player.closePlayer());

        expect(streamingService.pingSession).toHaveBeenCalledWith('session-1', 42, 1200, true, undefined);
    });

    it('shows the next file as paused while the engine holds a pause across it', () => {
        const { result } = renderPlayer();
        const { transport, events, playback } = fakeTransport();
        act(() => { result.current.host.attachTransport(transport); });
        act(() => result.current.player.playMedia(episode));
        expect(result.current.player.isPlaying).toBe(true);

        playback.paused = true;
        act(() => events.emit({ type: 'paused', paused: true }));
        act(() => result.current.player.playMedia({ ...episode, id: 'next', sessionId: 'session-2' }));

        expect(result.current.player.isPlaying).toBe(false);
    });

    it('is never paused by a long gap between pings, which the desktop shell handles itself', () => {
        const { result } = renderPlayer();
        const { transport } = fakeTransport();
        act(() => { result.current.host.attachTransport(transport); });
        act(() => result.current.player.playMedia(episode));

        vi.setSystemTime(Date.now() + 5 * 60_000);
        act(() => { vi.advanceTimersByTime(10_000); });

        expect(transport.pause).not.toHaveBeenCalled();
        expect(streamingService.pingSession).toHaveBeenLastCalledWith('session-1', 42, 1200, false, undefined);
    });

    it('drives the clock and the play state the chrome reads', () => {
        const { result } = renderPlayer();
        const { transport, events } = fakeTransport();
        act(() => { result.current.host.attachTransport(transport); });
        act(() => result.current.player.playMedia(episode));

        act(() => events.emit({ type: 'time', position: 61, duration: 1300 }));
        expect(result.current.time).toEqual({ currentTime: 61, duration: 1300 });

        act(() => events.emit({ type: 'paused', paused: true }));
        expect(result.current.player.isPlaying).toBe(false);
    });

    it('takes the play, pause and seek calls', () => {
        const { result } = renderPlayer();
        const { transport } = fakeTransport();
        act(() => { result.current.host.attachTransport(transport); });
        act(() => result.current.player.playMedia(episode));

        act(() => result.current.player.togglePlayPause());
        expect(transport.pause).toHaveBeenCalled();

        act(() => result.current.player.seek(300));
        expect(transport.seek).toHaveBeenCalledWith(300);
        expect(result.current.time.currentTime).toBe(300);

        act(() => result.current.player.skipForward(30));
        expect(transport.seek).toHaveBeenLastCalledWith(72);
    });

    it('is stopped on close, and the server hears the final position', async () => {
        const { result } = renderPlayer();
        const { transport } = fakeTransport();
        act(() => { result.current.host.attachTransport(transport); });
        act(() => result.current.player.playMedia(episode));

        await act(() => result.current.player.closePlayer());

        expect(transport.stop).toHaveBeenCalled();
        expect(streamingService.pingSession).toHaveBeenCalledWith('session-1', 42, 1200, false, undefined);
        expect(streamingService.stopSession).toHaveBeenCalledWith('session-1', undefined);
    });

    it('tells the server on close whether the video was paused', async () => {
        const { result } = renderPlayer();
        const { transport, playback } = fakeTransport();
        playback.paused = true;
        act(() => { result.current.host.attachTransport(transport); });
        act(() => result.current.player.playMedia(episode));

        await act(() => result.current.player.closePlayer());

        expect(streamingService.pingSession).toHaveBeenCalledWith('session-1', 42, 1200, true, undefined);
    });

    it('restarts a session from the position it reports', async () => {
        const { result } = renderPlayer();
        const { transport } = fakeTransport();
        act(() => { result.current.host.attachTransport(transport); });
        act(() => result.current.player.playMedia(episode));

        await act(() => result.current.player.changeStreams('video', 'audio', 'none'));

        expect(streamingService.pingSession).toHaveBeenCalledWith('session-1', 42, 1200, false, undefined);
        expect(streamingService.stopSession).toHaveBeenCalledWith('session-1', undefined);
        expect(streamingService.startSession).toHaveBeenCalledWith('episode', expect.any(String), 42, 'video', 'audio', undefined, undefined);
        expect(result.current.player.currentMedia?.startPosition).toBe(42);
    });

    it('hands the calls back to the <video> element once detached', () => {
        const { result } = renderPlayer();
        const { transport } = fakeTransport();
        let detach = () => { };
        act(() => { detach = result.current.host.attachTransport(transport); });
        act(() => detach());
        const video = document.createElement('video');
        result.current.player.videoRef.current = video;
        act(() => result.current.player.playMedia(episode));

        act(() => result.current.player.seek(12));

        expect(transport.seek).not.toHaveBeenCalled();
        expect(video.currentTime).toBe(12);
    });
});

interface VideoState {
    paused: boolean;
    seeking: boolean;
    readyState: number;
    currentTime?: number;
}

function videoAt(state: VideoState) {
    const video = document.createElement('video');
    Object.defineProperty(video, 'currentTime', { get: () => state.currentTime ?? 42, set: () => { } });
    Object.defineProperty(video, 'duration', { value: 1200 });
    Object.defineProperty(video, 'paused', { get: () => state.paused });
    Object.defineProperty(video, 'seeking', { get: () => state.seeking });
    Object.defineProperty(video, 'readyState', { get: () => state.readyState });
    return video;
}

const playingVideo = (): VideoState => ({ paused: false, seeking: false, readyState: HTMLMediaElement.HAVE_ENOUGH_DATA });

describe('the <video> element', () => {
    it.each([
        { paused: false, seeking: false, readyState: HTMLMediaElement.HAVE_ENOUGH_DATA, pingedPaused: false },
        { paused: false, seeking: false, readyState: HTMLMediaElement.HAVE_FUTURE_DATA, pingedPaused: false },
        { paused: false, seeking: false, readyState: HTMLMediaElement.HAVE_CURRENT_DATA, pingedPaused: true },
        { paused: false, seeking: false, readyState: HTMLMediaElement.HAVE_NOTHING, pingedPaused: true },
        { paused: false, seeking: true, readyState: HTMLMediaElement.HAVE_ENOUGH_DATA, pingedPaused: true },
        { paused: true, seeking: false, readyState: HTMLMediaElement.HAVE_ENOUGH_DATA, pingedPaused: true },
    ])('is pinged as paused only when it is paused, seeking or waiting for the stream: %o', ({ pingedPaused, ...state }) => {
        const { result } = renderPlayer();
        result.current.player.videoRef.current = videoAt(state);
        act(() => result.current.player.playMedia(episode));

        act(() => { vi.advanceTimersByTime(10_000); });

        expect(streamingService.pingSession).toHaveBeenLastCalledWith('session-1', 42, 1200, pingedPaused, undefined);
    });

    it.each([
        { waitedMs: 2_000, pingedPaused: true },
        { waitedMs: 1_500, pingedPaused: false },
    ])('tells the server on close that it was waiting for the stream only once that had lasted two seconds: %o', async ({ waitedMs, pingedPaused }) => {
        const state = { paused: false, seeking: false, readyState: HTMLMediaElement.HAVE_CURRENT_DATA };
        const { result } = renderPlayer();
        result.current.player.videoRef.current = videoAt(state);
        act(() => result.current.player.playMedia(episode));
        act(() => { vi.advanceTimersByTime(waitedMs); });

        await act(() => result.current.player.closePlayer());

        expect(streamingService.pingSession).toHaveBeenCalledWith('session-1', 42, 1200, pingedPaused, undefined);
    });

    it('is pinged as playing when a moment of buffering or a quick seek comes just before the ping', () => {
        const state = playingVideo();
        const { result } = renderPlayer();
        const video = videoAt(state);
        result.current.player.videoRef.current = video;
        act(() => result.current.player.playMedia(episode));

        act(() => { vi.advanceTimersByTime(8_500); });
        state.readyState = HTMLMediaElement.HAVE_CURRENT_DATA;
        video.dispatchEvent(new Event('waiting'));
        act(() => { vi.advanceTimersByTime(1_500); });

        expect(streamingService.pingSession).toHaveBeenLastCalledWith('session-1', 42, 1200, false, undefined);

        state.readyState = HTMLMediaElement.HAVE_ENOUGH_DATA;
        video.dispatchEvent(new Event('playing'));
        act(() => { vi.advanceTimersByTime(9_000); });
        state.seeking = true;
        video.dispatchEvent(new Event('seeking'));
        act(() => { vi.advanceTimersByTime(1_000); });

        expect(streamingService.pingSession).toHaveBeenLastCalledWith('session-1', 42, 1200, false, undefined);

        act(() => { vi.advanceTimersByTime(10_000); });

        expect(streamingService.pingSession).toHaveBeenLastCalledWith('session-1', 42, 1200, true, undefined);
    });

    it('is pinged as playing while its time moves on below HAVE_FUTURE_DATA', () => {
        const state: VideoState = { ...playingVideo(), readyState: HTMLMediaElement.HAVE_CURRENT_DATA, currentTime: 42 };
        const { result } = renderPlayer();
        const video = videoAt(state);
        result.current.player.videoRef.current = video;
        act(() => result.current.player.playMedia(episode));

        for (let i = 0; i < 40; i++) {
            act(() => { vi.advanceTimersByTime(250); });
            state.currentTime = 42 + (i + 1) / 4;
            act(() => { video.dispatchEvent(new Event('timeupdate')); });
        }

        expect(streamingService.pingSession).toHaveBeenLastCalledWith('session-1', 51.75, 1200, false, undefined);
    });
});

describe('a <video> in a browser after the computer slept', () => {
    it('is paused and pinged paused by the first ping that comes long after the one before', () => {
        const { result } = renderPlayer();
        result.current.player.videoRef.current = videoAt(playingVideo());
        act(() => result.current.player.playMedia(episode));

        vi.setSystemTime(Date.now() + 5 * 60_000);
        act(() => { vi.advanceTimersByTime(10_000); });

        expect(HTMLMediaElement.prototype.pause).toHaveBeenCalledTimes(1);
        expect(streamingService.pingSession).toHaveBeenCalledTimes(1);
        expect(streamingService.pingSession).toHaveBeenLastCalledWith('session-1', 42, 1200, true, undefined);
    });

    it.each(['resume', 'visibilitychange'])('is paused and pinged paused at once on the page\'s %s after a long gap', (event) => {
        const { result } = renderPlayer();
        result.current.player.videoRef.current = videoAt(playingVideo());
        act(() => result.current.player.playMedia(episode));
        act(() => { vi.advanceTimersByTime(10_000); });

        vi.setSystemTime(Date.now() + 5 * 60_000);
        act(() => { document.dispatchEvent(new Event(event)); });

        expect(HTMLMediaElement.prototype.pause).toHaveBeenCalledTimes(1);
        expect(streamingService.pingSession).toHaveBeenCalledTimes(2);
        expect(streamingService.pingSession).toHaveBeenLastCalledWith('session-1', 42, 1200, true, undefined);

        act(() => { vi.advanceTimersByTime(10_000); });

        expect(HTMLMediaElement.prototype.pause).toHaveBeenCalledTimes(1);
    });

    it('plays on through a hidden tab\'s pings a minute apart and a quick return to the page', () => {
        const { result } = renderPlayer();
        result.current.player.videoRef.current = videoAt(playingVideo());
        act(() => result.current.player.playMedia(episode));

        vi.setSystemTime(Date.now() + 50_000);
        act(() => { vi.advanceTimersByTime(10_000); });
        act(() => { document.dispatchEvent(new Event('visibilitychange')); });

        expect(HTMLMediaElement.prototype.pause).not.toHaveBeenCalled();
        expect(streamingService.pingSession).toHaveBeenCalledTimes(1);
        expect(streamingService.pingSession).toHaveBeenLastCalledWith('session-1', 42, 1200, false, undefined);
    });
});
