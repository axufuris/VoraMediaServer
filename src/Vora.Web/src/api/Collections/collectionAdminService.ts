import { apiClient } from '../client';
import { artworkKindQuery, postArtworkUpload, postArtworkUrl, type ArtworkKind, type ArtworkResult } from '../Media/artworkService';
import type { CollectionSortOrder } from './collectionService';
import type { PlaylistMediaType } from '../Music/smartPlaylistService';

export interface UpdateCollectionRequest {
    title: string;
    description?: string;
    posterUrl?: string;
    backdropUrl?: string;
    defaultSort: CollectionSortOrder;
    lockedFields: string[];
    makeGlobal?: boolean;
    sortProviderId?: string;
    externalListId?: string;
    autoSyncChronology: boolean;
    sortTitle?: string;
    visibleStartDate?: string;
    visibleEndDate?: string;
    visibleEveryYear?: boolean;
    hidden?: boolean;
    contentSyncProviderId?: string;
    contentSyncExternalId?: string;
    syncIntervalDays?: number;
    mirrorList?: boolean;
    rulesJson?: string;
    smartMediaType?: PlaylistMediaType;
}

export interface CreateCollectionRequest {
    title: string;
    description?: string;
    posterUrl?: string;
    backdropUrl?: string;
    defaultSort: CollectionSortOrder;
    sortProviderId?: string;
    externalListId?: string;
    autoSyncChronology: boolean;
    sortTitle?: string;
    visibleStartDate?: string;
    visibleEndDate?: string;
    visibleEveryYear?: boolean;
    systemGenerated?: boolean;
    libraryId?: string;
    contentSyncProviderId?: string;
    contentSyncExternalId?: string;
    syncIntervalDays?: number;
    mirrorList?: boolean;
    rulesJson?: string;
    smartMediaType?: PlaylistMediaType;
    lockedFields?: string[];
}

export const collectionAdminService = {
    createCollection: async (request: CreateCollectionRequest, serverId?: string): Promise<string> => {
        const response = await apiClient.post<{ id: string }>('/collections', request, { serverId });
        return response.data.id;
    },

    updateCollection: async (id: string, request: UpdateCollectionRequest, serverId?: string): Promise<void> => {
        await apiClient.put(`/collections/${id}`, request, { serverId });
    },

    setHidden: async (id: string, hidden: boolean, serverId?: string): Promise<void> => {
        await apiClient.put(`/collections/${id}/hidden`, { hidden }, { serverId });
    },

    getCollectionsHolding: async (mediaId: string, serverId?: string): Promise<string[]> =>
        (await apiClient.get<string[]>(`/collections/holding/${mediaId}`, { serverId })).data,

    addToCollection: async (collectionId: string, mediaId: string, serverId?: string): Promise<void> => {
        await apiClient.post(`/collections/${collectionId}/items/${mediaId}`, null, { serverId });
    },

    removeFromCollection: async (collectionId: string, mediaId: string, serverId?: string): Promise<void> => {
        await apiClient.delete(`/collections/${collectionId}/items/${mediaId}`, { serverId });
    },

    // Answers at once: the server queues the re-order and raises CollectionUpdated when it ends.
    syncChronology: async (collectionId: string, serverId?: string): Promise<void> => {
        await apiClient.post(`/collections/${collectionId}/sync-chronology`, null, { serverId });
    },

    reorderItems: async (collectionId: string, mediaItemIds: string[], serverId?: string): Promise<void> => {
        await apiClient.put(`/collections/${collectionId}/items/reorder`, { mediaItemIds }, { serverId });
    },

    setItemChronology: async (collectionId: string, mediaItemId: string, inUniverseYear: number | null, locked: boolean, serverId?: string): Promise<void> => {
        await apiClient.put(`/collections/${collectionId}/items/${mediaItemId}/chronology`, { inUniverseYear, locked }, { serverId });
    },

    deleteCollection: async (id: string, serverId?: string): Promise<void> => {
        await apiClient.delete(`/collections/${id}`, { serverId });
    },

    getArtworkOptions: async (collectionId: string, serverId?: string): Promise<ArtworkResult[]> => {
        const response = await apiClient.get<ArtworkResult[]>(`/collections/${collectionId}/artwork`, { serverId });
        return response.data;
    },

    fetchProviderArtwork: async (collectionId: string, providerId: string, serverId?: string): Promise<void> => {
        await apiClient.post(`/collections/${collectionId}/artwork/fetch?providerId=${providerId}`, null, { serverId });
    },

    findProviderArtwork: async (providerId: string, title: string, serverId?: string): Promise<ArtworkResult[]> => {
        const query = new URLSearchParams({ providerId, title }).toString();
        const response = await apiClient.get<ArtworkResult[]>(`/collections/artwork/search?${query}`, { serverId });
        return response.data;
    },

    uploadArtwork: (collectionId: string, kind: ArtworkKind, file: File, serverId?: string): Promise<string> =>
        postArtworkUpload(`/collections/${collectionId}`, kind, file, serverId),

    addArtworkUrl: (collectionId: string, kind: ArtworkKind, url: string, serverId?: string): Promise<string> =>
        postArtworkUrl(`/collections/${collectionId}`, kind, url, serverId),

    selectArtwork: async (collectionId: string, kind: ArtworkKind, url: string, serverId?: string): Promise<void> => {
        await apiClient.put(`/collections/${collectionId}/artwork/selected?${artworkKindQuery(kind)}`, JSON.stringify(url), {
            headers: { 'Content-Type': 'application/json' },
            serverId,
        });
    },

    deleteArtwork: async (artworkId: string, serverId?: string): Promise<void> => {
        await apiClient.delete(`/collections/artwork/${artworkId}`, { serverId });
    }
};