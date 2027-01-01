import { apiClient } from '../client';

export type FavoriteKind = 'titles' | 'series' | 'people';
export type Favorites = Record<FavoriteKind, string[]>;

export const favoriteService = {
    getFavorites: async (serverId?: string): Promise<Favorites> =>
        (await apiClient.get<Favorites>('/favorites', { serverId })).data,

    addFavorite: async (kind: FavoriteKind, id: string, serverId?: string): Promise<void> => {
        await apiClient.put(`/favorites/${kind}/${id}`, undefined, { serverId });
    },

    removeFavorite: async (kind: FavoriteKind, id: string, serverId?: string): Promise<void> => {
        await apiClient.delete(`/favorites/${kind}/${id}`, { serverId });
    },
};
