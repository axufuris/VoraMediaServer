import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { isWaiting, watchWaiting } from './mediaWaiting';

interface FakeState {
    seeking: boolean;
    readyState: number;
    currentTime: number;
}

function fakeVideo(state: FakeState) {
    const video = document.createElement('video');
    Object.defineProperty(video, 'seeking', { get: () => state.seeking });
    Object.defineProperty(video, 'readyState', { get: () => state.readyState });
    Object.defineProperty(video, 'currentTime', { get: () => state.currentTime });
    return video;
}

const playing = (): FakeState => ({ seeking: false, readyState: HTMLMediaElement.HAVE_ENOUGH_DATA, currentTime: 600 });

beforeEach(() => {
    vi.useFakeTimers();
});

afterEach(() => {
    vi.useRealTimers();
});

describe('waiting for the stream', () => {
    it('counts only once the <video> has been without the next frames for two seconds', () => {
        const state = playing();
        const video = fakeVideo(state);
        watchWaiting(video);

        state.readyState = HTMLMediaElement.HAVE_CURRENT_DATA;
        video.dispatchEvent(new Event('waiting'));
        vi.advanceTimersByTime(1_999);
        expect(isWaiting(video)).toBe(false);

        vi.advanceTimersByTime(1);
        expect(isWaiting(video)).toBe(true);

        state.readyState = HTMLMediaElement.HAVE_ENOUGH_DATA;
        video.dispatchEvent(new Event('playing'));
        expect(isWaiting(video)).toBe(false);
    });

    it('counts a seek only while it has been going on for two seconds', () => {
        const state = playing();
        const video = fakeVideo(state);
        watchWaiting(video);

        state.seeking = true;
        state.currentTime = 1200;
        video.dispatchEvent(new Event('seeking'));
        video.dispatchEvent(new Event('timeupdate'));
        vi.advanceTimersByTime(1_500);
        expect(isWaiting(video)).toBe(false);

        vi.advanceTimersByTime(500);
        expect(isWaiting(video)).toBe(true);

        state.seeking = false;
        video.dispatchEvent(new Event('seeked'));
        expect(isWaiting(video)).toBe(false);
    });

    it('starts the two seconds again when a seek ends but the frames are still not there', () => {
        const state = playing();
        const video = fakeVideo(state);
        watchWaiting(video);
        state.seeking = true;
        video.dispatchEvent(new Event('seeking'));
        vi.advanceTimersByTime(3_000);

        state.seeking = false;
        state.readyState = HTMLMediaElement.HAVE_METADATA;
        video.dispatchEvent(new Event('seeked'));

        expect(isWaiting(video)).toBe(false);
        vi.advanceTimersByTime(2_000);
        expect(isWaiting(video)).toBe(true);
    });

    it('never counts a <video> whose time moves on below HAVE_FUTURE_DATA', () => {
        const state = { ...playing(), readyState: HTMLMediaElement.HAVE_CURRENT_DATA };
        const video = fakeVideo(state);
        watchWaiting(video);

        for (let i = 0; i < 40; i++) {
            vi.advanceTimersByTime(250);
            state.currentTime += 0.25;
            video.dispatchEvent(new Event('timeupdate'));
            expect(isWaiting(video)).toBe(false);
        }

        vi.advanceTimersByTime(999);
        expect(isWaiting(video)).toBe(false);
        vi.advanceTimersByTime(1);
        expect(isWaiting(video)).toBe(true);
    });

    it('counts a <video> already without frames from when it was first watched', () => {
        const state = { ...playing(), readyState: HTMLMediaElement.HAVE_NOTHING };
        const video = fakeVideo(state);

        expect(isWaiting(video)).toBe(false);
        vi.advanceTimersByTime(2_000);
        expect(isWaiting(video)).toBe(true);
    });
});
