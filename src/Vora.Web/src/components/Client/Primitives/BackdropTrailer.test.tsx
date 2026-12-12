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

    it('waits a moment over the image, then starts the trailer with its sound down and hidden', async () => {
        render(<BackdropTrailer extraId="extra-1" serverId="server-1" active />);
        expect(start).not.toHaveBeenCalled();

        await act(async () => { await vi.advanceTimersByTimeAsync(2000); });

        expect(start).toHaveBeenCalledWith('extra-1', 'server-1');
        const video = videoElement();
        expect(video.src).toContain('/api/streaming/play/trailer-session');
        expect(video.muted).toBe(false);
        expect(video.volume).toBe(0);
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

        setTimes(video, 85.5, 90);
        act(() => { video.dispatchEvent(new Event('timeupdate')); });
        expect(video.style.opacity).toBe('1');

        setTimes(video, 86, 90);
        act(() => { video.dispatchEvent(new Event('timeupdate')); });
        expect(video.style.opacity).toBe('0');
    });

    it('raises the sound with the fade in and lowers it with the fade out', async () => {
        render(<BackdropTrailer extraId="extra-1" active />);
        await startPlaying();
        const video = videoElement();

        act(() => { vi.advanceTimersByTime(1500); });
        expect(video.volume).toBeGreaterThan(0.4);
        expect(video.volume).toBeLessThan(0.6);
        act(() => { vi.advanceTimersByTime(1500); });
        expect(video.volume).toBe(1);

        setTimes(video, 86, 90);
        act(() => { video.dispatchEvent(new Event('timeupdate')); });
        act(() => { vi.advanceTimersByTime(2000); });
        expect(video.volume).toBeCloseTo(0.5, 1);
        act(() => { vi.advanceTimersByTime(2000); });
        expect(video.volume).toBe(0);
    });

    it('plays muted when the browser refuses to start it with sound', async () => {
        const play = vi.spyOn(HTMLMediaElement.prototype, 'play')
            .mockRejectedValueOnce(new DOMException('needs a gesture', 'NotAllowedError'))
            .mockResolvedValue(undefined);
        render(<BackdropTrailer extraId="extra-1" active />);
        await act(async () => { await vi.advanceTimersByTimeAsync(2000); });

        expect(play).toHaveBeenCalledTimes(2);
        expect(videoElement().muted).toBe(true);
        expect(stop).not.toHaveBeenCalled();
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
