import { describe, expect, it, vi } from 'vitest';
import { renderHook } from '@testing-library/react';
import type { PlayableMedia } from '../../contexts/usePlayer';
import { useCloseWhenPlayerExpands } from './useCloseWhenPlayerExpands';

const mocks = vi.hoisted(() => ({ player: { currentMedia: null as PlayableMedia | null, isMinimized: false } }));
vi.mock('../../contexts/usePlayer', () => ({ usePlayer: () => mocks.player }));

const live: PlayableMedia = { id: 'news', title: 'News', streamUrl: 'http://tv/news', playbackContextType: 'LiveTv' };

const track = (start: { currentMedia: PlayableMedia | null; isMinimized: boolean }) => {
    mocks.player = start;
    const close = vi.fn();
    const view = renderHook(() => useCloseWhenPlayerExpands(close));
    const become = (next: { currentMedia: PlayableMedia | null; isMinimized: boolean }) => {
        mocks.player = next;
        view.rerender();
    };
    return { close, become };
};

describe('useCloseWhenPlayerExpands', () => {
    it('closes once when the mini player opens to full screen', () => {
        const { close, become } = track({ currentMedia: live, isMinimized: true });
        become({ currentMedia: live, isMinimized: true });
        expect(close).not.toHaveBeenCalled();

        become({ currentMedia: live, isMinimized: false });
        become({ currentMedia: live, isMinimized: false });
        expect(close).toHaveBeenCalledTimes(1);
    });

    it('closes when something starts playing full screen over the page', () => {
        const { close, become } = track({ currentMedia: null, isMinimized: false });
        become({ currentMedia: live, isMinimized: false });
        expect(close).toHaveBeenCalledTimes(1);
    });

    it('leaves alone a dialog opened over the full player, and one the player only minimizes over', () => {
        const { close, become } = track({ currentMedia: live, isMinimized: false });
        become({ currentMedia: live, isMinimized: true });
        become({ currentMedia: null, isMinimized: true });
        expect(close).not.toHaveBeenCalled();
    });
});
