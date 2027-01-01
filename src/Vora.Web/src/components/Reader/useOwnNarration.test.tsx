import { act, renderHook, waitFor } from '@testing-library/react';
import { useOwnNarration } from './useOwnNarration';

const state = vi.hoisted(() => ({
    player: { isPlaying: false, togglePlayPause: vi.fn() },
    sources: [] as { startPosition: number; address?: string; fail?: () => void }[],
}));
vi.mock('../../contexts/usePlayer', () => ({ usePlayer: () => state.player }));
vi.mock('../../utils/loadHls', () => ({
    loadHls: async () => class {
        static isSupported() { return true; }
        static Events = { ERROR: 'error' };
        private readonly source: (typeof state.sources)[number];
        constructor({ startPosition }: { startPosition: number }) {
            this.source = { startPosition };
            state.sources.push(this.source);
        }
        on(_name: string, listener: (event: string, data: { fatal: boolean }) => void) { this.source.fail = () => listener('error', { fatal: true }); }
        loadSource(address: string) { this.source.address = address; }
        attachMedia(audio: HTMLAudioElement) { audio.dispatchEvent(new Event('loadedmetadata')); }
        destroy() { return undefined; }
    },
}));

describe('useOwnNarration', () => {
    const play = vi.spyOn(HTMLMediaElement.prototype, 'play').mockImplementation(async function (this: HTMLMediaElement) { this.dispatchEvent(new Event('play')); });
    const pause = vi.spyOn(HTMLMediaElement.prototype, 'pause').mockImplementation(function (this: HTMLMediaElement) { this.dispatchEvent(new Event('pause')); });

    beforeEach(() => {
        vi.clearAllMocks();
        state.sources.length = 0;
        state.player.isPlaying = false;
    });

    it('is nothing until the book says where its recording is', () => {
        expect(renderHook(() => useOwnNarration(null, vi.fn())).result.current).toBeUndefined();
    });

    it('asks for the sound only when it is played, from that sentence, and quiets other music', async () => {
        state.player.isPlaying = true;
        const { result, rerender } = renderHook(() => useOwnNarration('/n.m3u8', vi.fn()));
        expect(state.sources).toHaveLength(0);

        act(() => result.current!.onToggle(12));
        await waitFor(() => expect(play).toHaveBeenCalled());

        expect(state.player.togglePlayPause).toHaveBeenCalledTimes(1);
        expect(state.sources[0]).toMatchObject({ startPosition: 12, address: '/n.m3u8' });
        expect(result.current).toMatchObject({ seconds: 12, playing: true, started: true });

        state.player.isPlaying = false;
        rerender();
        pause.mockClear();
        state.player.isPlaying = true;
        rerender();
        expect(pause).toHaveBeenCalled();
        expect(result.current!.playing).toBe(false);
    });

    it('says when the recording cannot be played, and tries again on the next press', async () => {
        const failed = vi.fn();
        const { result } = renderHook(() => useOwnNarration('/n.m3u8', failed));
        act(() => result.current!.onToggle(0));
        await waitFor(() => expect(state.sources).toHaveLength(1));
        act(() => state.sources[0].fail!());
        expect(failed).toHaveBeenCalledTimes(1);
        expect(result.current).toMatchObject({ playing: false, started: false });
        act(() => result.current!.onToggle(3));
        await waitFor(() => expect(state.sources).toHaveLength(2));
    });
});
