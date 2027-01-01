import { apiClient } from '../client';
import type { BookListItem } from '../Books/bookService';
import type { ComicIssueItem } from '../Comics/comicService';
import type { PlaylistMediaType, SmartPlaylistSummaryVM } from '../Music/smartPlaylistService';
import type { PopularitySource } from '../Music/musicService';

export interface PlaylistSummaryVM {
    id: string;
    name: string;
    description?: string;
    mediaType: PlaylistMediaType;
    itemCount: number;
    // The owner's uploaded cover. Null means build one from posterUrls, which
    // holds up to four different images in playlist order.
    imageUrl?: string | null;
    posterUrls: string[];
    backdropUrls: string[];

    // Visible, read-only, to every profile on the server once shared. isOwner is
    // false for someone else's shared playlist: hide the edit controls, because
    // every edit endpoint answers 404 to anyone but the owner.
    isShared: boolean;
    isOwner: boolean;
    ownerName: string;
}

export interface PlaylistItemVM {
    id: string;
    mediaItemId: string;
    order: number;
    title: string;
    tvShowTitle?: string;
    seasonNumber?: number;
    episodeNumber?: number;
    endEpisodeNumber?: number;
    releaseYear?: number;
    type: string;
    posterUrl?: string;
    backgroundUrl?: string;
    durationMinutes?: number;
    contentRating?: string;
    isPlayed: boolean;
    resumePositionSeconds: number;

    artistName?: string;
    albumTitle?: string;
    albumId?: string;
    albumArtworkUrl?: string;
    trackNumber?: number;
    durationSeconds?: number;
    globalListeners?: number | null;
    popularitySource?: PopularitySource | null;

    book?: BookListItem | null;
    comicIssue?: ComicIssueItem | null;
}

export interface PlaylistDetailsVM extends PlaylistSummaryVM {
    items: PlaylistItemVM[];
}

// What other profiles have shared, both kinds in one response so the Shared tab
// can lay them out the way the owner's own list does.
export interface SharedPlaylistsVM {
    manual: PlaylistSummaryVM[];
    smart: SmartPlaylistSummaryVM[];
}

export const playlistService = {
    getPlaylists: async (serverId?: string): Promise<PlaylistSummaryVM[]> => {
        const response = await apiClient.get<PlaylistSummaryVM[]>('/playlists', { serverId });
        return response.data;
    },
    getPlaylist: async (id: string, serverId?: string): Promise<PlaylistDetailsVM> => {
        const response = await apiClient.get<PlaylistDetailsVM>(`/playlists/${id}`, { serverId });
        return response.data;
    },
    createPlaylist: async (name: string, description?: string, mediaType: PlaylistMediaType = 'Mixed', serverId?: string): Promise<{ id: string }> => {
        const response = await apiClient.post<{ id: string }>('/playlists', { name, description, mediaType }, { serverId });
        return response.data;
    },
    // The player's queue kept as a music playlist, songs in queue order. Ids
    // the server doesn't know are dropped rather than failing the save.
    createPlaylistFromQueue: async (name: string, mediaIds: string[], serverId?: string): Promise<{ id: string }> => {
        return await playlistService.createPlaylistWithItems(name, 'Music', mediaIds, serverId);
    },
    createPlaylistWithItems: async (name: string, mediaType: PlaylistMediaType, mediaIds: string[], serverId?: string): Promise<{ id: string }> => {
        const response = await apiClient.post<{ id: string }>('/playlists', { name, mediaType, mediaItemIds: mediaIds }, { serverId });
        return response.data;
    },
    addToPlaylist: async (playlistId: string, mediaId: string, serverId?: string) => {
        await apiClient.post(`/playlists/${playlistId}/items/${mediaId}`, null, { serverId });
    },
    removeFromPlaylist: async (playlistId: string, itemId: string, serverId?: string) => {
        await apiClient.delete(`/playlists/${playlistId}/items/${itemId}`, { serverId });
    },
    reorderPlaylist: async (playlistId: string, itemIds: string[], serverId?: string) => {
        await apiClient.put(`/playlists/${playlistId}/reorder`, { playlistItemIds: itemIds }, { serverId });
    },
    markAllUnplayed: async (playlistId: string, serverId?: string) => {
        await apiClient.post(`/playlists/${playlistId}/unwatch-all`, null, { serverId });
    },
    deletePlaylist: async (playlistId: string, serverId?: string) => {
        await apiClient.delete(`/playlists/${playlistId}`, { serverId });
    },
    getPlaylistsContainingItem: async (mediaId: string, serverId?: string): Promise<string[]> => {
        const response = await apiClient.get<string[]>(`/playlists/contains/${mediaId}`, { serverId });
        return response.data;
    },
    removeMediaFromPlaylist: async (playlistId: string, mediaId: string, serverId?: string) => {
        await apiClient.delete(`/playlists/${playlistId}/media/${mediaId}`, { serverId });
    },
    // Owner only. PNG, JPEG or WebP up to 10 MB. Returns the new cover's url.
    uploadImage: async (playlistId: string, file: File, serverId?: string): Promise<string> => {
        const data = new FormData();
        data.append('file', file);
        const response = await apiClient.post<{ url: string }>(`/playlists/${playlistId}/image`, data, {
            headers: { 'Content-Type': 'multipart/form-data' },
            serverId
        });
        return response.data.url;
    },
    // Back to the mosaic built from the playlist's items.
    removeImage: async (playlistId: string, serverId?: string): Promise<void> => {
        await apiClient.delete(`/playlists/${playlistId}/image`, { serverId });
    },
    updatePlaylist: async (playlistId: string, name: string, description?: string, serverId?: string) => {
        await apiClient.put(`/playlists/${playlistId}`, { name, description }, { serverId });
    },
    getShared: async (serverId?: string): Promise<SharedPlaylistsVM> => {
        const response = await apiClient.get<SharedPlaylistsVM>('/playlists/shared', { serverId });
        return response.data;
    },
    setShared: async (playlistId: string, isShared: boolean, serverId?: string): Promise<void> => {
        await apiClient.put(`/playlists/${playlistId}/sharing`, { isShared }, { serverId });
    },
    // Returns the new playlist, which the viewer owns and which starts unshared.
    copy: async (playlistId: string, serverId?: string): Promise<{ id: string }> => {
        const response = await apiClient.post<{ id: string }>(`/playlists/${playlistId}/copy`, null, { serverId });
        return response.data;
    }
};