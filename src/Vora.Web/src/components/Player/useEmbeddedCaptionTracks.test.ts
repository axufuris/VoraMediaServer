import { act, renderHook } from '@testing-library/react';
import { describe, expect, it } from 'vitest';
import { useEmbeddedCaptionTracks } from './useEmbeddedCaptionTracks';

function videoWithTracks() {
    const textTracks = new EventTarget();
    const video = document.createElement('video');
    Object.defineProperty(video, 'textTracks', { value: textTracks });
    const addTrack = (kind: string) => {
        const event = new Event('addtrack');
        Object.defineProperty(event, 'track', { value: { kind } });
        act(() => { textTracks.dispatchEvent(event); });
    };
    return { ref: { current: video }, addTrack };
}

describe('useEmbeddedCaptionTracks', () => {
    it('offers captions once a captions track is added to the video', () => {
        const { ref, addTrack } = videoWithTracks();
        const { result } = renderHook(() => useEmbeddedCaptionTracks(ref));
        expect(result.current).toBe(false);

        addTrack('captions');

        expect(result.current).toBe(true);
    });

    it('ignores tracks that are not captions or subtitles', () => {
        const { ref, addTrack } = videoWithTracks();
        const { result } = renderHook(() => useEmbeddedCaptionTracks(ref));

        addTrack('metadata');

        expect(result.current).toBe(false);
    });
});
