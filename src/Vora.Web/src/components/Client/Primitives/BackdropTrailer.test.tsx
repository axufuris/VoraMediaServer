import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { act, cleanup, fireEvent, render, screen } from '@testing-library/react';
import { streamingService, type StartSessionResponse } from '../../../api/Streaming/streamingService';
import { StorageKeys } from '../../../utils/storageKeys';
import { useBackdropTrailer } from './BackdropTrailer';

vi.mock('../../../api/Streaming/streamingService', () => ({
    streamingService: {
        startExtraPreview: vi.fn(),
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

const start = vi.mocked(streamingService.startExtraPreview);
const stop = vi.mocked(streamingService.stopSession);

type Seen = Pick<IntersectionObserverEntry, 'isIntersecting' | 'intersectionRatio'>;
let observers: Array<(entries: Seen[]) => void> = [];

class FakeIntersectionObserver {
    constructor(callback: (entries: Seen[]) => void) {
        observers.push(callback);
    }
    observe() { return undefined; }
    disconnect() { return undefined; }
}

function Hero({ extraId, serverId, active }: { extraId?: string; serverId?: string; active: boolean }) {
    const trailer = useBackdropTrailer({ extraId, serverId, active });
    return (
        <header>
            <button type="button">Play</button>
            {trailer.video}
            {trailer.controls}
        </header>
    );
}

function videoElement(): HTMLVideoElement {
    return screen.getByTestId('backdrop-trailer') as HTMLVideoElement;
}

function muteButton(): HTMLElement | null {
    return screen.queryByRole('button', { name: 'Mute trailer' });
}

function setTimes(video: HTMLVideoElement, currentTime: number, duration: number) {
    Object.defineProperty(video, 'currentTime', { configurable: true, value: currentTime });
    Object.defineProperty(video, 'duration', { configurable: true, value: duration });
}

function setPaused(video: HTMLVideoElement, paused: boolean) {
    Object.defineProperty(video, 'paused', { configurable: true, value: paused });
}

function setTabHidden(hidden: boolean) {
    Object.defineProperty(document, 'visibilityState', { configurable: true, value: hidden ? 'hidden' : 'visible' });
    act(() => { document.dispatchEvent(new Event('visibilitychange')); });
}

function heroOnScreen(share: number) {
    act(() => { observers.forEach(callback => callback([{ isIntersecting: share > 0, intersectionRatio: share }])); });
}

async function startPlaying() {
    await act(async () => { await vi.advanceTimersByTimeAsync(2000); });
    act(() => { videoElement().dispatchEvent(new Event('playing')); });
}

describe('useBackdropTrailer', () => {
    beforeEach(() => {
        vi.useFakeTimers();
        observers = [];
        start.mockResolvedValue(session);
        vi.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue(undefined);
        vi.spyOn(HTMLMediaElement.prototype, 'pause').mockImplementation(() => undefined);
        vi.spyOn(HTMLMediaElement.prototype, 'load').mockImplementation(() => undefined);
    });

    afterEach(() => {
        cleanup();
        vi.useRealTimers();
        vi.restoreAllMocks();
        vi.unstubAllGlobals();
        Reflect.deleteProperty(document, 'visibilityState');
        localStorage.removeItem(StorageKeys.trailerMuted);
        start.mockReset();
        stop.mockClear();
    });

    it('waits a moment over the image, then asks for a preview and starts it with its sound down and hidden', async () => {
        render(<Hero extraId="extra-1" serverId="server-1" active />);
        expect(start).not.toHaveBeenCalled();

        await act(async () => { await vi.advanceTimersByTimeAsync(2000); });

        expect(start).toHaveBeenCalledWith('extra-1', 'server-1');
        const video = videoElement();
        expect(video.src).toContain('/api/streaming/play/trailer-session');
        expect(video.muted).toBe(false);
        expect(video.volume).toBe(0);
        expect(video.loop).toBe(false);
        expect(video.style.opacity).toBe('0');
        expect(muteButton()).toBeNull();
    });

    it('keeps the image when the server will not play the trailer without a transcode', async () => {
        start.mockResolvedValue(null);
        render(<Hero extraId="extra-1" active />);
        await act(async () => { await vi.advanceTimersByTimeAsync(5000); });

        expect(start).toHaveBeenCalledTimes(1);
        expect(videoElement().getAttribute('src')).toBeNull();
        expect(videoElement().style.opacity).toBe('0');
        expect(muteButton()).toBeNull();
        expect(stop).not.toHaveBeenCalled();
    });

    it('fades in once it plays and back out to the image before its last frame', async () => {
        render(<Hero extraId="extra-1" active />);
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
        render(<Hero extraId="extra-1" active />);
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

    it('offers a mute button while it shows that turns the sound off and back on', async () => {
        render(<Hero extraId="extra-1" active />);
        await startPlaying();
        const video = videoElement();
        const button = muteButton();
        expect(button).not.toBeNull();
        expect(button).toHaveAttribute('aria-pressed', 'false');

        fireEvent.click(button as HTMLElement);
        expect(video.muted).toBe(true);
        expect(muteButton()).toHaveAttribute('aria-pressed', 'true');

        fireEvent.click(muteButton() as HTMLElement);
        expect(video.muted).toBe(false);
        expect(muteButton()).toHaveAttribute('aria-pressed', 'false');
    });

    it('plays muted, with the button pressed, when the browser refuses to start it with sound', async () => {
        const play = vi.spyOn(HTMLMediaElement.prototype, 'play')
            .mockRejectedValueOnce(new DOMException('needs a gesture', 'NotAllowedError'))
            .mockResolvedValue(undefined);
        render(<Hero extraId="extra-1" active />);
        await startPlaying();

        expect(play).toHaveBeenCalledTimes(2);
        expect(videoElement().muted).toBe(true);
        expect(muteButton()).toHaveAttribute('aria-pressed', 'true');
        expect(stop).not.toHaveBeenCalled();
    });

    it('turns the sound up when unmuted after a refusal left it silent', async () => {
        vi.spyOn(HTMLMediaElement.prototype, 'play')
            .mockRejectedValueOnce(new DOMException('needs a gesture', 'NotAllowedError'))
            .mockResolvedValue(undefined);
        render(<Hero extraId="extra-1" active />);
        await startPlaying();
        const video = videoElement();
        video.volume = 0;

        fireEvent.click(muteButton() as HTMLElement);
        expect(video.muted).toBe(false);
        expect(video.volume).toBe(1);
    });

    it('keeps a mute for every later trailer until the viewer unmutes one', async () => {
        const first = render(<Hero extraId="extra-1" active />);
        await startPlaying();
        fireEvent.click(muteButton() as HTMLElement);
        expect(localStorage.getItem(StorageKeys.trailerMuted)).toBe('true');
        first.unmount();

        render(<Hero extraId="extra-2" active />);
        await startPlaying();
        expect(videoElement().muted).toBe(true);
        expect(muteButton()).toHaveAttribute('aria-pressed', 'true');

        fireEvent.click(muteButton() as HTMLElement);
        expect(videoElement().muted).toBe(false);
        expect(localStorage.getItem(StorageKeys.trailerMuted)).toBeNull();
    });

    it('does not keep a mute the browser forced on it', async () => {
        vi.spyOn(HTMLMediaElement.prototype, 'play')
            .mockRejectedValueOnce(new DOMException('needs a gesture', 'NotAllowedError'))
            .mockResolvedValue(undefined);
        render(<Hero extraId="extra-1" active />);
        await startPlaying();

        expect(videoElement().muted).toBe(true);
        expect(localStorage.getItem(StorageKeys.trailerMuted)).toBeNull();
    });

    it('does not start while the hero is scrolled away, and starts once it is back', async () => {
        vi.stubGlobal('IntersectionObserver', FakeIntersectionObserver);
        render(<Hero extraId="extra-1" active />);
        heroOnScreen(0.2);
        await act(async () => { await vi.advanceTimersByTimeAsync(5000); });
        expect(start).not.toHaveBeenCalled();

        heroOnScreen(1);
        await act(async () => { await vi.advanceTimersByTimeAsync(1000); });
        heroOnScreen(0);
        await act(async () => { await vi.advanceTimersByTimeAsync(5000); });
        expect(start).not.toHaveBeenCalled();

        heroOnScreen(0.6);
        await act(async () => { await vi.advanceTimersByTimeAsync(2000); });
        expect(start).toHaveBeenCalledTimes(1);
    });

    it('pauses when the hero is scrolled away and carries on when it is back', async () => {
        vi.stubGlobal('IntersectionObserver', FakeIntersectionObserver);
        render(<Hero extraId="extra-1" active />);
        heroOnScreen(1);
        await startPlaying();
        const video = videoElement();
        const pause = vi.mocked(HTMLMediaElement.prototype.pause);
        const play = vi.mocked(HTMLMediaElement.prototype.play);
        const playsBefore = play.mock.calls.length;

        heroOnScreen(0.3);
        expect(pause).toHaveBeenCalled();
        expect(stop).not.toHaveBeenCalled();

        setPaused(video, true);
        Object.defineProperty(video, 'currentSrc', { configurable: true, value: session.streamUrl });
        heroOnScreen(0.9);
        expect(play.mock.calls.length).toBe(playsBefore + 1);
    });

    it('pauses while the tab is hidden and carries on when it is shown', async () => {
        render(<Hero extraId="extra-1" active />);
        await startPlaying();
        const video = videoElement();
        const pause = vi.mocked(HTMLMediaElement.prototype.pause);
        const play = vi.mocked(HTMLMediaElement.prototype.play);
        const playsBefore = play.mock.calls.length;

        setTabHidden(true);
        expect(pause).toHaveBeenCalled();

        setPaused(video, true);
        Object.defineProperty(video, 'currentSrc', { configurable: true, value: session.streamUrl });
        setTabHidden(false);
        expect(play.mock.calls.length).toBe(playsBefore + 1);
    });

    it('ends its session when the trailer ends, gives the image back and never plays it again', async () => {
        const { rerender } = render(<Hero extraId="extra-1" active />);
        await startPlaying();

        act(() => { videoElement().dispatchEvent(new Event('ended')); });
        expect(stop).toHaveBeenCalledWith('trailer-session', undefined);
        expect(videoElement().style.opacity).toBe('0');
        expect(muteButton()).toBeNull();

        rerender(<Hero extraId="extra-1" active={false} />);
        rerender(<Hero extraId="extra-1" active />);
        await act(async () => { await vi.advanceTimersByTimeAsync(5000); });
        expect(start).toHaveBeenCalledTimes(1);
    });

    it('plays each trailer once, so a trailer that played is not replayed after another one', async () => {
        const { rerender } = render(<Hero extraId="show-trailer" active />);
        await startPlaying();
        act(() => { videoElement().dispatchEvent(new Event('ended')); });

        rerender(<Hero extraId="season-trailer" active />);
        await startPlaying();
        expect(start).toHaveBeenLastCalledWith('season-trailer', undefined);
        act(() => { videoElement().dispatchEvent(new Event('ended')); });

        rerender(<Hero extraId="show-trailer" active />);
        await act(async () => { await vi.advanceTimersByTimeAsync(5000); });
        expect(start).toHaveBeenCalledTimes(2);
    });

    it('does not replay when the hero comes back on screen after the trailer ended', async () => {
        vi.stubGlobal('IntersectionObserver', FakeIntersectionObserver);
        render(<Hero extraId="extra-1" active />);
        heroOnScreen(1);
        await startPlaying();
        const video = videoElement();
        act(() => { video.dispatchEvent(new Event('ended')); });
        const play = vi.mocked(HTMLMediaElement.prototype.play);
        const playsBefore = play.mock.calls.length;

        setPaused(video, true);
        Object.defineProperty(video, 'currentSrc', { configurable: true, value: session.streamUrl });
        heroOnScreen(0);
        heroOnScreen(1);
        expect(play.mock.calls.length).toBe(playsBefore);
    });

    it('moves focus to the hero when the trailer ends under the mute button', async () => {
        render(<Hero extraId="extra-1" active />);
        await startPlaying();
        act(() => { muteButton()?.focus(); });
        expect(document.activeElement).toBe(muteButton());

        act(() => { videoElement().dispatchEvent(new Event('ended')); });
        expect(document.activeElement).toBe(screen.getByRole('button', { name: 'Play' }));
    });

    it('stops for good when the player takes the screen mid-trailer', async () => {
        const { rerender } = render(<Hero extraId="extra-1" active />);
        await startPlaying();

        rerender(<Hero extraId="extra-1" active={false} />);
        expect(stop).toHaveBeenCalledWith('trailer-session', undefined);
        expect(videoElement().style.opacity).toBe('0');
        expect(muteButton()).toBeNull();

        rerender(<Hero extraId="extra-1" active />);
        await act(async () => { await vi.advanceTimersByTimeAsync(5000); });
        expect(start).toHaveBeenCalledTimes(1);
    });

    it('still plays later when Play was pressed before the trailer started', async () => {
        const { rerender } = render(<Hero extraId="extra-1" active />);
        await act(async () => { await vi.advanceTimersByTimeAsync(1000); });
        rerender(<Hero extraId="extra-1" active={false} />);
        await act(async () => { await vi.advanceTimersByTimeAsync(5000); });
        expect(start).not.toHaveBeenCalled();

        rerender(<Hero extraId="extra-1" active />);
        await act(async () => { await vi.advanceTimersByTimeAsync(2000); });
        expect(start).toHaveBeenCalledTimes(1);
    });

    it('starts later when the player was up while the page opened', async () => {
        const { rerender } = render(<Hero extraId="extra-1" active={false} />);
        await act(async () => { await vi.advanceTimersByTimeAsync(5000); });
        expect(start).not.toHaveBeenCalled();

        rerender(<Hero extraId="extra-1" active />);
        await act(async () => { await vi.advanceTimersByTimeAsync(2000); });
        expect(start).toHaveBeenCalledTimes(1);
    });

    it('leaves the backdrop alone without a trailer', () => {
        render(<Hero active />);
        expect(screen.queryByTestId('backdrop-trailer')).toBeNull();
        expect(muteButton()).toBeNull();
    });
});
