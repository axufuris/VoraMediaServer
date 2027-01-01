import { apiClient } from '../client';
import type { SmartListEntry } from '../Collections/smartListService';
import type { LibraryItem } from '../Media/libraryService';

export interface RecommendationListVM {
    title: string;
    description?: string;
    weight: number;
    isAi?: boolean;
    items: LibraryItem[];
}

export interface ReadingRecommendationList {
    title: string;
    description?: string;
    weight: number;
    isAi: boolean;
    type: 'Book' | 'Audiobook' | 'ComicSeries';
    entries: SmartListEntry[];
}

export const recommendationService = {
    getReading: async (serverId?: string, excludeLibraryIds?: string[]): Promise<ReadingRecommendationList[]> => {
        const response = await apiClient.get<ReadingRecommendationList[]>('/recommendations/reading', {
            params: { excludeLibraryIds: excludeLibraryIds?.join(',') || undefined },
            serverId
        });
        return response.data;
    },

    getLibraryReading: async (libraryId: string, serverId?: string): Promise<ReadingRecommendationList[]> => {
        const response = await apiClient.get<ReadingRecommendationList[]>(`/libraries/${libraryId}/recommendations/reading`, { serverId });
        return response.data;
    },

    getLibraryRecommendations: async (libraryId: string, providerId?: string, serverId?: string): Promise<RecommendationListVM[]> => {
        const response = await apiClient.get<RecommendationListVM[]>(`/libraries/${libraryId}/recommendations`, {
            params: { providerId },
            serverId
        });
        return response.data;
    },

    getProviders: async (serverId?: string): Promise<string[]> => {
        const response = await apiClient.get<string[]>('/recommendations/providers', { serverId });
        return response.data;
    },

    getGlobalRecommendations: async (providerId?: string, serverId?: string, excludeLibraryIds?: string[]): Promise<RecommendationListVM[]> => {
        const response = await apiClient.get<RecommendationListVM[]>('/recommendations/global', {
            params: { providerId, excludeLibraryIds: excludeLibraryIds?.join(',') || undefined },
            serverId
        });
        return response.data;
    }

};