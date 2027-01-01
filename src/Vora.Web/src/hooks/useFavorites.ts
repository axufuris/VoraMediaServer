import { useCallback, useEffect, useMemo, useSyncExternalStore } from 'react';
import { profileIdForServer } from '../api/client';
import { favoriteService, type FavoriteKind, type Favorites } from '../api/Favorites/favoriteService';
import { menuAction, type MenuEntry } from '../components/Client/Primitives/menuEntries';
import { useDialog } from '../dialogs';
import { serverVault } from '../utils/serverVault';
import { useSignalREvent } from './useSignalREvent';

const known = new Map<string, Favorites>();
const latestLoad = new Map<string, number>();
const watchers = new Map<string, Set<() => void>>();

const publish = (key: string, favorites: Favorites) => {
    known.set(key, favorites);
    watchers.get(key)?.forEach(notify => notify());
};

const load = async (key: string, serverId?: string): Promise<void> => {
    const turn = (latestLoad.get(key) ?? 0) + 1;
    latestLoad.set(key, turn);
    try {
        const found = await favoriteService.getFavorites(serverId);
        if (latestLoad.get(key) === turn) publish(key, found);
    } catch (error) {
        console.error('Failed to load the favorites', error);
    }
};

const withChange = (favorites: Favorites, kind: FavoriteKind, id: string, wanted: boolean): Favorites => {
    const others = favorites[kind].filter(other => other !== id);
    return { ...favorites, [kind]: wanted ? [id, ...others] : others };
};

export interface FavoritesAccess {
    favorites?: Favorites;
    isFavorite: (kind: FavoriteKind, id: string) => boolean;
    toggle: (kind: FavoriteKind, id: string) => Promise<void>;
    menuFor: (kind: FavoriteKind, id: string) => MenuEntry[];
}

export function useFavorites(serverId?: string): FavoritesAccess {
    const dialog = useDialog();
    const key = `${serverId ?? serverVault.getActiveServer()?.id ?? ''}|${profileIdForServer(serverId) ?? ''}`;

    const subscribe = useCallback((notify: () => void) => {
        const watching = watchers.get(key) ?? new Set();
        watchers.set(key, watching);
        watching.add(notify);
        return () => { watching.delete(notify); };
    }, [key]);
    const favorites = useSyncExternalStore(subscribe, () => known.get(key));

    useEffect(() => {
        if (watchers.get(key)?.size === 1) void load(key, serverId);
    }, [key, serverId]);
    useSignalREvent('FavoritesChanged', useCallback(() => { void load(key, serverId); }, [key, serverId]));

    return useMemo<FavoritesAccess>(() => {
        const isFavorite = (kind: FavoriteKind, id: string) => favorites?.[kind].includes(id) ?? false;
        const toggle = async (kind: FavoriteKind, id: string) => {
            const before = known.get(key);
            if (!before) return;
            const wanted = !before[kind].includes(id);
            latestLoad.set(key, (latestLoad.get(key) ?? 0) + 1);
            publish(key, withChange(before, kind, id, wanted));
            try {
                await (wanted ? favoriteService.addFavorite(kind, id, serverId) : favoriteService.removeFavorite(kind, id, serverId));
            } catch (error) {
                console.error('Failed to change the favorites', error);
                publish(key, withChange(known.get(key) ?? before, kind, id, !wanted));
                await dialog.alert({ title: 'Could not save that', message: 'Please try again.', tone: 'danger' });
            }
        };
        return {
            favorites,
            isFavorite,
            toggle,
            menuFor: (kind, id) => favorites
                ? [menuAction('favorite', isFavorite(kind, id) ? 'Remove from favorites' : 'Add to favorites', () => { void toggle(kind, id); })]
                : [],
        };
    }, [dialog, favorites, key, serverId]);
}
