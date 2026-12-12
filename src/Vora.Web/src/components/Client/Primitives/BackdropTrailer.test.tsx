import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { act, cleanup, render, screen } from '@testing-library/react';
import { streamingService, type StartSessionResponse } from '../../../api/Streaming/streamingService';
import BackdropTrailer from './BackdropTrailer';

vi.mock('../../../api/Streaming/streamingService', () => ({
    streamingService: {
        startInPageExtraSession: vi.fn(),
        stopSession: vi.fn(() => Promise.resolve()),
        pingSession: vi.fn(() => Promise.resolve()),
    },
}));

const session = {
    sessionId: 'trailer-session',
    streamUrl: '/api/streaming/play/trailer-session?t=signed',
    container: 'mp4',
    strategy: 'DirectPlay',
} as StartSessionResponse;

const start = vi.mocked(streamingService.startInPageExtraSession);
const stop = vi.mocked(streamingService.stopSession);

function videoElement(): HTMLVideoElement {
    return screen.getByTestId('backdrop-trailer') as HTMLVideoElement;
}

function setTimes(video: HTMLVideoElement, currentTime: number, duration: number) {
    Object.defineProperty(video, 'currentTime', { configurable: true, value: currentTime });
    Object.defineProperty(video, 'duration', { configurable: true, value: duration });
}

async function startPlaying() {
    await act(async () => { await vi.advanceTimersByTimeAsync(2000); });
    act(() => { videoElement().dispatchEvent(new Event('playing')); });
}

describe('BackdropTrailer', () => {
    beforeEach(() => {
        vi.useFakeTimers();
        start.mockResolvedValue(session);
        vi.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue(undefined);
        vi.spyOn(HTMLMediaElement.prototype, 'pause').mockImplementation(() => undefined);
        vi.spyOn(HTMLMediaElement.prototype, 'load').mockImplementation(() => undefined);
    });

    afterEach(() => {
        cleanup();
        vi.useRealTimers();
        vi.restoreAllMocks();
        start.mockReset();
        stop.mockClear();
    });

    it('waits a moment over the image, then starts the trailer muted and hidden', async () => {
        render(<BackdropTrailer extraId="extra-1" serverId="server-1" active />);
        expect(start).not.toHaveBeenCalled();

        await act(async () => { await vi.advanceTimersByTimeAsync(2000); });

        expect(start).toHaveBeenCalledWith('extra-1', 'server-1');
        const video = videoElement();
        expect(video.src).toContain('/api/streaming/play/trailer-session');
        expect(video.muted).toBe(true);
        expect(video.loop).toBe(false);
        expect(video.style.opacity).toBe('0');
    });

    it('fades in once it plays and back out to the image before its last frame', async () => {
        render(<BackdropTrailer extraId="extra-1" active />);
        await startPlaying();
        const video = videoElement();
        expect(video.style.opacity).toBe('1');

        setTimes(video, 50, 90);
        act(() => { video.dispatchEvent(new Event('timeupdate')); });
        expect(video.style.opacity).toBe('1');

        setTimes(video, 88, 90);
        act(() => { video.dispatchEvent(new Event('timeupdate')); });
        expect(video.style.opacity).toBe('0');
    });

    it('ends its session when the trailer ends and never plays it again', async () => {
        const { rerender } = render(<BackdropTrailer extraId="extra-1" active />);
        await startPlaying();

        act(() => { videoElement().dispatchEvent(new Event('ended')); });
        expect(stop).toHaveBeenCalledWith('trailer-session', undefined);

        rerender(<BackdropTrailer extraId="extra-1" active={false} />);
        rerender(<BackdropTrailer extraId="extra-1" active />);
        await act(async () => { await vi.advanceTimersByTimeAsync(5000); });
        expect(start).toHaveBeenCalledTimes(1);
    });

    it('stops for good when the player takes the screen mid-trailer', async () => {
        const { rerender } = render(<BackdropTrailer extraId="extra-1" active />);
        await startPlaying();

        rerender(<BackdropTrailer extraId="extra-1" active={false} />);
        expect(stop).toHaveBeenCalledWith('trailer-session', undefined);
        expect(videoElement().style.opacity).toBe('0');

        rerender(<BackdropTrailer extraId="extra-1" active />);
        await act(async () => { await vi.advanceTimersByTimeAsync(5000); });
        expect(start).toHaveBeenCalledTimes(1);
    });

    it('starts later when the player was up while the page opened', async () => {
        const { rerender } = render(<BackdropTrailer extraId="extra-1" active={false} />);
        await act(async () => { await vi.advanceTimersByTimeAsync(5000); });
        expect(start).not.toHaveBeenCalled();

        rerender(<BackdropTrailer extraId="extra-1" active />);
        await act(async () => { await vi.advanceTimersByTimeAsync(2000); });
        expect(start).toHaveBeenCalledTimes(1);
    });
});
