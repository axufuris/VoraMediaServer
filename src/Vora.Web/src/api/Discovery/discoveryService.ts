import { apiClient } from '../client';
import type { ReadingType } from './readingRequestService';

export interface Showtime {
    time: string;
    format: string;
    ticketUrl?: string;
}

export interface Theater {
    name: string;
    address: string;
    showtimes: Showtime[];
}

export interface DiscoveryRowConfig {
    id: string;
    rowId: string;
    providerId: string;
    name: string;
    providerName?: string;
    orderIndex: number;
    isEnabled: boolean;
    // Screen, EBook, Audiobook or Comic. Left out by a server that only has films and shows.
    section?: string;
}

export interface DiscoveryCreator {
    name: string;
    // Set when the author has a page of their own.
    externalId?: string | null;
}

export type DiscoveryRequestStatus = 'Pending' | 'Approved' | 'Denied' | 'Processing' | 'Available';

export interface DiscoveryItem {
    externalId: string;
    providerId: string;
    title: string;
    type: string;
    year?: number;
    releaseDate?: string;
    posterUrl?: string;
    contentRating?: string;
    inLibrary?: boolean;
    // Set when the title is in the library, so a client can open the local copy.
    mediaItemId?: string;
    // The same book in the library as the other kind: its audiobook, or its e-book.
    otherEditionId?: string | null;
    authors?: DiscoveryCreator[] | null;
    requestStatus?: DiscoveryRequestStatus | null;
}

export interface CastMember {
    externalId: string;
    name: string;
    role: string;
    profileImageUrl?: string;
}

export interface Trailer {
    name: string;
    url: string;
}

export interface DiscoveryActor {
    externalId: string;
    providerId: string;
    name: string;
    biography?: string;
    placeOfBirth?: string;
    birthday?: string;
    deathday?: string;
    profileImageUrl?: string;
    filmography: DiscoveryItem[];
}

export interface DiscoveryItemDetails extends DiscoveryItem {
    overview?: string;
    backgroundUrl?: string;
    nextAirDate?: string;
    runtimeMinutes?: number;
    rating?: number;
    genres?: string[];
    studios?: string[];
    cast: CastMember[];
    trailers: Trailer[];
    narrators?: string[] | null;
    seriesName?: string | null;
    seriesNumber?: string | null;
    pageCount?: number | null;
    sourceName?: string | null;
    sourceUrl?: string | null;
}


export const discoveryService = {
    getAdminConfigs: async (serverId?: string): Promise<DiscoveryRowConfig[]> => {
        const response = await apiClient.get<DiscoveryRowConfig[]>('/discovery/config', { serverId });
        return response.data;
    },
    updateAdminConfigs: async (configs: DiscoveryRowConfig[], serverId?: string): Promise<void> => {
        await apiClient.put('/discovery/config', configs, { serverId });
    },

    getRowItems: async (providerId: string, rowId: string, page: number = 1, serverId?: string): Promise<DiscoveryItem[]> => {
        const response = await apiClient.get<DiscoveryItem[]>(`/discovery/rows/${providerId}/${rowId}/items?page=${page}`, { serverId });
        return response.data;
    },
    getItemDetails: async (providerId: string, type: string, externalId: string, serverId?: string): Promise<DiscoveryItemDetails> => {
        const response = await apiClient.get<DiscoveryItemDetails>(`/discovery/details/${providerId}/${type}/${encodeURIComponent(externalId)}`, { serverId });
        return response.data;
    },
    getActorDetails: async (providerId: string, externalId: string, serverId?: string): Promise<DiscoveryActor> => {
        const response = await apiClient.get<DiscoveryActor>(`/discovery/actor/${providerId}/${encodeURIComponent(externalId)}`, { serverId });
        return response.data;
    },
    getShowtimes: async (movieTitle: string, location?: string, maxTheaters?: number, serverId?: string): Promise<Theater[]> => {
        const params = new URLSearchParams({ movieTitle });
        if (location) params.set('location', location);
        if (maxTheaters) params.set('maxTheaters', String(maxTheaters));
        const response = await apiClient.get<Theater[]>(`/discovery/theater/showtimes?${params.toString()}`, { serverId });
        return response.data;
    },

    getTheaterAutoLoad: async (serverId?: string): Promise<boolean> => {
        const response = await apiClient.get<boolean>(`/discovery/theater/auto-load`, { serverId });
        return response.data;
    },

    search: async (query: string, serverId?: string): Promise<DiscoveryItem[]> => {
        const response = await apiClient.get<DiscoveryItem[]>(`/discovery/search?q=${encodeURIComponent(query)}`, { serverId });
        return response.data;
    },
    searchReading: async (type: ReadingType, query: string, serverId?: string): Promise<DiscoveryItem[]> => {
        const response = await apiClient.get<DiscoveryItem[]>('/discovery/search', { params: { q: query, type }, serverId });
        return response.data;
    },
    getRequestStatus: async (externalId: string, type: string, serverId?: string): Promise<DiscoveryRequestStatus | null> => {
        const response = await apiClient.get<{ status: DiscoveryRequestStatus | null }>(`/requests/status?externalId=${externalId}&type=${type}`, { serverId });
        return response.data.status ?? null;
    },
};