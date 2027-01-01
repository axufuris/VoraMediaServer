import { apiClient } from '../client';

export interface RequestServerVM {
    id?: string;
    name: string;
    providerId: string;
    mediaType: string;
    hostname: string;
    port: number;
    useSsl: boolean;
    apiKey: string;
    urlBase: string;
    isDefault: boolean;
    is4K: boolean;
    providesReleaseCalendar: boolean;
    providerSettingsJson: string;
    isEnabled: boolean;
}

// An app requests can be sent to, and the kinds of media it takes.
export interface RequestProviderVM {
    id: string;
    name: string;
    mediaTypes: string[];
    defaultPort: number;
}

export interface ProviderOptionDto {
    id: string;
    name: string;
    // The kinds of media it is for, when it isn't for everything the app takes.
    mediaTypes?: string[] | null;
}

export interface ProviderOptionsRequestDto {
    providerId: string;
    optionType: string;
    hostname: string;
    port: number;
    useSsl: boolean;
    apiKey: string;
    urlBase: string;
}

export interface MediaRequestUserVM {
    profileId: string;
    requestedAt: string;
    profile: {
        name: string;
        profileImageUrl?: string;
    };
}

export interface MediaRequestVM {
    id: string;
    providerId: string;
    externalId: string;
    type: string;
    title: string;
    posterUrl?: string;
    // For a book: who wrote it, and whether the e-book and the audiobook were both asked for.
    author?: string | null;
    bothFormats?: boolean;
    status: number; // 0=Pending, 1=Approved, 2=Denied, 3=Processing, 4=Available
    createdAt: string;
    // What the approval rules decided when the request was made: the reason codes,
    // a sentence for each, and how much of a show is still missing.
    autoApproved: boolean;
    approvalReasons: string[];
    approvalMessages: string[];
    missingEpisodes: number | null;
    missingSeasons: number | null;
    // The request server it was sent to. A server from before this was added leaves it out.
    assignedServerName?: string | null;
    requesters: MediaRequestUserVM[];
}

export type RequestStage = 'NotRequested' | 'Requested' | 'Searching' | 'Downloading' | 'Importing' | 'NeedsAttention' | 'Available';

export interface RequestProgressVM {
    stage: RequestStage;
    percent?: number | null;
    have?: number | null;
    wanted?: number | null;
    message?: string | null;
}

export const requestAdminService = {
    getServers: async (serverId?: string): Promise<RequestServerVM[]> => {
        const response = await apiClient.get<RequestServerVM[]>('/requests/servers', { serverId });
        return response.data;
    },

    getProviders: async (serverId?: string): Promise<RequestProviderVM[]> => {
        const response = await apiClient.get<RequestProviderVM[]>('/requests/servers/providers', { serverId });
        return response.data;
    },

    saveServer: async (server: RequestServerVM, serverId?: string): Promise<void> => {
        if (server.id && server.id !== '00000000-0000-0000-0000-000000000000') {
            await apiClient.put(`/requests/servers/${server.id}`, server, { serverId });
        } else {
            await apiClient.post('/requests/servers', server, { serverId });
        }
    },

    deleteServer: async (id: string, serverId?: string): Promise<void> => {
        await apiClient.delete(`/requests/servers/${id}`, { serverId });
    },

    getRequests: async (serverId?: string): Promise<MediaRequestVM[]> => {
        const response = await apiClient.get<MediaRequestVM[]>('/requests', { serverId });
        return response.data;
    },

    getPendingCount: async (serverId?: string): Promise<number> => {
        const response = await apiClient.get<{ pending: number }>('/requests/pending-count', { serverId });
        return response.data.pending;
    },

    approveRequest: async (requestId: string, profileId?: number, serverId?: string): Promise<void> => {
        let url = `/requests/${requestId}/approve`;
        if (profileId) url += `?profileId=${profileId}`;
        await apiClient.put(url, null, { serverId });
    },

    getProgress: async (requestId: string, serverId?: string): Promise<RequestProgressVM> => {
        const response = await apiClient.get<RequestProgressVM>(`/requests/${requestId}/progress`, { serverId });
        return response.data;
    },

    deleteRequest: async (requestId: string, serverId?: string): Promise<void> => {
        await apiClient.delete(`/requests/${requestId}`, { serverId });
    },

    getProviderOptions: async (request: ProviderOptionsRequestDto, serverId?: string): Promise<ProviderOptionDto[]> => {
        const response = await apiClient.post<ProviderOptionDto[]>('/requests/servers/options', request, { serverId });
        return response.data;
    }
};