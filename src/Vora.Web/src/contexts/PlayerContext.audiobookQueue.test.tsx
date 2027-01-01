import { act, renderHook, waitFor } from '@testing-library/react';
import type { ReactNode } from 'react';
import { describe, expect, it, vi } from 'vitest';
import { PlayerProvider } from './PlayerContext';
import { usePlayer, type PlayableMedia } from './usePlayer';

const resolved = () => Promise.resolve(undefined);
vi.mock('../api/Music/musicService', () => ({ musicService: new Proxy({}, { get: () => resolved }) }));
vi.mock('../api/Streaming/streamingService', () => ({ streamingService: new Proxy({}, { get: () => resolved }) }));
vi.mock('../hooks/useSignalREvent', () => ({ useSignalREvent: () => { } }));
vi.mock('../dialogs', () => ({ useDialog: () => ({ alert: resolved, confirm: resolved, prompt: resolved }) }));

const wrapper = ({ children }: { children: ReactNode }) => <PlayerProvider>{children}</PlayerProvider>;
const book = (id: string): PlayableMedia => ({ id, title: id, subtitle: '', streamUrl: '', playbackContextType: 'Audiobook' });
const books = [book('one'), book('two'), book('three')];

async function playing(play: (player: ReturnType<typeof usePlayer>) => void) {
    const video = document.createElement('video');
    const { result, rerender } = renderHook(() => {
        const player = usePlayer();
        player.videoRef.current = video;
        return player;
    }, { wrapper });
    act(() => play(result.current));
    rerender();
    const end = async () => {
        act(() => { video.dispatchEvent(new Event('ended')); });
        await act(async () => { await new Promise(done => setTimeout(done, 5)); });
    };
    return { result, end };
}

describe('a queue of audiobooks', () => {
    it('goes on to the next book when one ends, and stops after the last', async () => {
        const { result, end } = await playing(player => player.playQueue(books, 1));
        await waitFor(() => expect(result.current.currentMedia?.id).toBe('two'));

        await end();
        expect(result.current.currentMedia?.id).toBe('three');

        await end();
        expect(result.current.currentMedia?.id).toBe('three');
    });

    it('keeps its order when music is set to shuffle', async () => {
        const { result } = await playing(player => player.toggleShuffle());
        act(() => result.current.playQueue(books, 0));

        expect(result.current.queue.map(each => each.id)).toEqual(['one', 'two', 'three']);
    });

    it('is left alone by a book started on its own', async () => {
        const { result, end } = await playing(player => player.playQueue(books, 0));
        act(() => result.current.playMedia(book('other')));
        await waitFor(() => expect(result.current.currentMedia?.id).toBe('other'));

        await end();

        expect(result.current.currentMedia?.id).toBe('other');
    });
});
