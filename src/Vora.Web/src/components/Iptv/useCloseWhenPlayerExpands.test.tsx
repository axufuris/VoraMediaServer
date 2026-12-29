import { describe, expect, it, vi } from 'vitest';
import { renderHook } from '@testing-library/react';
import type { PlayableMedia } from '../../contexts/usePlayer';
import { useCloseWhenPlayerExpands } from './useCloseWhenPlayerExpands';

interface PlayerState {
    currentMedia: PlayableMedia | null;
    isMinimized: boolean;
    isFullscreen?: boolean;
}

const mocks = vi.hoisted(() => ({ player: { currentMedia: null as PlayableMedia | null, isMinimized: false, isFullscreen: false } }));
vi.mock('../../contexts/usePlayer', () => ({ usePlayer: () => mocks.player }));

const live: PlayableMedia = { id: 'news', title: 'News', streamUrl: 'http://tv/news', playbackContextType: 'LiveTv' };
const song: PlayableMedia = { id: 'song', title: 'Song', streamUrl: 'http://music/song', playbackContextType: 'Music' };

const track = (start: PlayerState) => {
    mocks.player = { isFullscreen: false, ...start };
    const close = vi.fn();
    const view = renderHook(() => useCloseWhenPlayerExpands(close));
    const become = (next: PlayerState) => {
        mocks.player = { isFullscreen: false, ...next };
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

    it('closes when music opens its full screen, which keeps the player minimized', () => {
        const { close, become } = track({ currentMedia: song, isMinimized: true });
        become({ currentMedia: song, isMinimized: true, isFullscreen: false });
        expect(close).not.toHaveBeenCalled();

        become({ currentMedia: song, isMinimized: true, isFullscreen: true });
        become({ currentMedia: song, isMinimized: true, isFullscreen: true });
        expect(close).toHaveBeenCalledTimes(1);

        become({ currentMedia: song, isMinimized: true, isFullscreen: false });
        expect(close).toHaveBeenCalledTimes(1);
    });

    it('leaves the page alone while music plays in its bar, whatever the minimized flag says', () => {
        const { close, become } = track({ currentMedia: song, isMinimized: true });
        become({ currentMedia: song, isMinimized: false, isFullscreen: false });
        expect(close).not.toHaveBeenCalled();
    });
});
