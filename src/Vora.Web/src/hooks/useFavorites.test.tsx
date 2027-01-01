import { act, renderHook, waitFor } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { DialogProvider } from '../dialogs';
import { useFavorites } from './useFavorites';

const mocks = vi.hoisted(() => ({ getFavorites: vi.fn(), addFavorite: vi.fn(), removeFavorite: vi.fn(), events: new Map<string, () => void>() }));

vi.mock('../api/Favorites/favoriteService', () => ({ favoriteService: mocks }));
vi.mock('./useSignalREvent', () => ({ useSignalREvent: (name: string, handler: () => void) => { mocks.events.set(name, handler); } }));

const show = (serverId: string) => renderHook(() => useFavorites(serverId), { wrapper: DialogProvider });

beforeEach(() => {
    vi.clearAllMocks();
    mocks.getFavorites.mockResolvedValue({ titles: ['a'], series: [], people: [] });
    mocks.addFavorite.mockResolvedValue(undefined);
    mocks.removeFavorite.mockResolvedValue(undefined);
});

describe('useFavorites', () => {
    it('asks once for everything on the page and shows a change everywhere', async () => {
        const first = show('s1');
        const second = show('s1');
        await waitFor(() => expect(second.result.current.isFavorite('titles', 'a')).toBe(true));
        expect(mocks.getFavorites).toHaveBeenCalledTimes(1);

        await act(() => first.result.current.toggle('titles', 'b'));

        expect(mocks.addFavorite).toHaveBeenCalledWith('titles', 'b', 's1');
        expect(second.result.current.isFavorite('titles', 'b')).toBe(true);
        await act(() => second.result.current.toggle('titles', 'a'));
        expect(mocks.removeFavorite).toHaveBeenCalledWith('titles', 'a', 's1');
        expect(first.result.current.isFavorite('titles', 'a')).toBe(false);
    });

    it('takes a change back when the server refuses it', async () => {
        vi.spyOn(console, 'error').mockImplementation(() => undefined);
        mocks.addFavorite.mockRejectedValue(new Error('offline'));
        const { result } = show('s2');
        await waitFor(() => expect(result.current.favorites).toBeDefined());

        act(() => { void result.current.toggle('people', 'p'); });
        expect(result.current.isFavorite('people', 'p')).toBe(true);

        await waitFor(() => expect(result.current.isFavorite('people', 'p')).toBe(false));
    });

    it('follows another device', async () => {
        const { result } = show('s3');
        await waitFor(() => expect(result.current.favorites).toBeDefined());
        mocks.getFavorites.mockResolvedValue({ titles: [], series: ['s'], people: [] });

        act(() => mocks.events.get('FavoritesChanged')?.());

        await waitFor(() => expect(result.current.isFavorite('series', 's')).toBe(true));
    });

    it('offers nothing on a server without favorites', async () => {
        const logged = vi.spyOn(console, 'error').mockImplementation(() => undefined);
        mocks.getFavorites.mockRejectedValue(new Error('404'));
        const { result } = show('s4');
        await waitFor(() => expect(logged).toHaveBeenCalled());

        expect(result.current.favorites).toBeUndefined();
        expect(result.current.menuFor('titles', 'a')).toEqual([]);
    });
});
