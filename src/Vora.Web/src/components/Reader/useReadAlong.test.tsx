import { act, renderHook } from '@testing-library/react';
import { useReadAlong } from './useReadAlong';

const player = vi.hoisted(() => ({
    context: { currentMedia: null as { id: string; playbackContextType: string } | null, isPlaying: false, playMedia: vi.fn(), seek: vi.fn(), setMinimized: vi.fn(), togglePlayPause: vi.fn() },
    time: { currentTime: 0 },
}));
vi.mock('../../contexts/usePlayer', () => ({ usePlayer: () => player.context, usePlayerTime: () => player.time }));

const narration = { audiobook: { id: 'audio', title: 'Paper Boats', authors: null, coverUrl: null } };

describe('useReadAlong', () => {
    beforeEach(() => {
        vi.clearAllMocks();
        player.context.currentMedia = null;
        player.context.isPlaying = false;
        player.time.currentTime = 0;
    });

    it('is nothing for a book without timings', () => {
        expect(renderHook(() => useReadAlong(undefined)).result.current).toBeUndefined();
    });

    it('starts the audiobook at the sentence, and keeps to it until the sound is there', () => {
        const { result, rerender } = renderHook(() => useReadAlong(narration));
        act(() => result.current!.onToggle(120));
        expect(player.context.playMedia).toHaveBeenCalledWith(expect.objectContaining({ id: 'audio', startPosition: 120 }));
        expect(player.context.setMinimized).toHaveBeenCalledWith(true);

        player.context.currentMedia = { id: 'audio', playbackContextType: 'Audiobook' };
        player.context.isPlaying = true;
        rerender();
        expect(result.current!.seconds).toBe(120);
        player.time = { currentTime: 120.4 };
        rerender();
        player.time = { currentTime: 190 };
        rerender();
        expect(result.current!.seconds).toBe(190);
    });

    it('moves the audiobook that is already loaded instead of starting it again', () => {
        player.context.currentMedia = { id: 'audio', playbackContextType: 'Audiobook' };
        const { result } = renderHook(() => useReadAlong(narration));
        act(() => result.current!.onSeek(50));
        expect(player.context.seek).toHaveBeenCalledWith(50);
        expect(player.context.togglePlayPause).toHaveBeenCalled();
        expect(player.context.playMedia).not.toHaveBeenCalled();
    });
});
