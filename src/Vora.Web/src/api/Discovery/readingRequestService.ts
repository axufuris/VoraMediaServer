import { apiClient } from '../client';
import type { DiscoveryRequestStatus } from './discoveryService';

export type ReadingType = 'EBook' | 'Audiobook' | 'Comic';

export interface ReadingRequestType {
    type: ReadingType;
    // Whether the person picks the formats, and whether both are picked to begin with.
    letsPersonChoose: boolean;
    startsOnBoth: boolean;
}

export interface RequestableTitle {
    externalId: string;
    title: string;
    author?: string | null;
    year?: number | null;
    publisher?: string | null;
    description?: string | null;
    issueCount?: number | null;
    issueNumber?: string | null;
    releaseDate?: string | null;
    hasBothFormats: boolean;
    coverUrl?: string | null;
    mediaItemId?: string | null;
    requestStatus?: DiscoveryRequestStatus | null;
}

export interface RequestableTitles {
    titles: RequestableTitle[];
    message?: string | null;
}

export interface RequestableMatch {
    title?: RequestableTitle | null;
    message?: string | null;
}

export interface ReadingRequestOutcome {
    requestStatus: DiscoveryRequestStatus;
    autoApproved: boolean;
    couldNotSend?: boolean;
}

export const readingRequestService = {
    // Empty when nothing can be requested, and for a server too old to take these requests.
    getTypes: async (serverId?: string): Promise<ReadingRequestType[]> => {
        try {
            const response = await apiClient.get<ReadingRequestType[]>('/requests/reading/types', { serverId });
            return Array.isArray(response.data) ? response.data : [];
        } catch {
            return [];
        }
    },

    search: async (type: ReadingType, query: string, serverId?: string): Promise<RequestableTitles> => {
        const response = await apiClient.get<RequestableTitles>('/requests/reading/search', { params: { type, q: query }, serverId });
        return response.data;
    },

    // The same title on the request server, for one found in Discover.
    match: async (type: ReadingType, title: string, author: string | undefined, serverId?: string): Promise<RequestableMatch> => {
        const response = await apiClient.get<RequestableMatch>('/requests/reading/match', { params: { type, title, author }, serverId });
        return response.data;
    },

    // The issues a run has that the library doesn't. Empty when there is nothing to offer, and for an older server.
    getMissingIssues: async (runId: string, serverId?: string): Promise<RequestableTitle[]> => {
        try {
            const response = await apiClient.get<RequestableTitles>('/requests/reading/missing-issues', { params: { runId }, serverId });
            return Array.isArray(response.data?.titles) ? response.data.titles : [];
        } catch {
            return [];
        }
    },

    request: async (type: ReadingType, title: RequestableTitle, bothFormats: boolean, serverId?: string): Promise<ReadingRequestOutcome> => {
        const response = await apiClient.post<ReadingRequestOutcome>('/requests/reading', {
            type, externalId: title.externalId, title: title.title, author: title.author, year: title.year, coverUrl: title.coverUrl, bothFormats,
        }, { serverId });
        return response.data;
    },
};
