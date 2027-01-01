import { apiClient } from '../client';

export type RequestApprovalMode = 'Disabled' | 'Manual' | 'Automatic' | 'Conditional';
export type AccountRequestApproval = 'ServerDefault' | 'Manual' | 'Automatic' | 'Conditional';

export interface ApprovalLimit {
    enabled: boolean;
    value: number;
}

export interface RequestApprovalRules {
    autoApproveMovies: boolean;
    autoApproveShows: boolean;
    // Left out by a server from before these could be requested.
    autoApproveEBooks?: boolean;
    autoApproveAudiobooks?: boolean;
    autoApproveComics?: boolean;
    approveNextInSeries?: boolean;
    approveKnownAuthors?: boolean;
    approveKnownComics?: boolean;
    maxReadingRequestsPerWeek?: ApprovalLimit;
    maxMissingEpisodes: ApprovalLimit;
    maxMissingSeasons: ApprovalLimit;
    maxEpisodesPerSeason: ApprovalLimit;
    includeSpecials: boolean;
    countExistingEpisodes: boolean;
    countQueuedEpisodes: boolean;
    requireApprovalForIncompleteMetadata: boolean;
    manualSeriesTypes: string[];
    manualGenreIds: number[];
    manualStatuses: string[];
}

export interface ApprovalChoice {
    key: string;
    label: string;
    recommendedManual: boolean;
    reason?: string | null;
}

// The recommended values and their reasons come from the server, so every client
// offers the same advice.
export interface RequestApprovalSettings {
    mode: RequestApprovalMode;
    rules: RequestApprovalRules;
    defaultMode: RequestApprovalMode;
    recommendedMode: RequestApprovalMode;
    recommended: RequestApprovalRules;
    recommendedReasons: Record<string, string>;
    seriesTypes: ApprovalChoice[];
    genres: ApprovalChoice[];
    statuses: ApprovalChoice[];
}

export interface AccountRequestApprovalVM {
    userId: string;
    requestApproval: AccountRequestApproval;
    effectiveMode: RequestApprovalMode;
    serverMode: RequestApprovalMode;
    customRules: RequestApprovalRules | null;
}

export interface RequestDecision {
    requestStatus: 'Pending' | 'Approved' | 'Denied' | 'Processing' | 'Available';
    autoApproved: boolean;
    reasons: string[];
    messages: string[];
    missingEpisodes: number | null;
    missingSeasons: number | null;
    mode: RequestApprovalMode;
    // Every rule the decision went through, in order: what the title has, what the
    // rule allows, and whether it passed, failed or is switched off.
    checks: ApprovalCheck[];
}

export type ApprovalCheckOutcome = 'Passed' | 'Failed' | 'Off';

export interface ApprovalCheck {
    rule: string;
    found: string;
    allowed: string;
    outcome: ApprovalCheckOutcome;
}

export interface CheckRequestApproval {
    externalId: string;
    type: 'Movie' | 'TvShow';
    providerId?: string;
    userId?: string;
}

export const requestApprovalService = {
    getSettings: async (serverId?: string): Promise<RequestApprovalSettings> => {
        const response = await apiClient.get<RequestApprovalSettings>('/requests/approval', { serverId });
        return response.data;
    },

    saveSettings: async (mode: RequestApprovalMode, rules: RequestApprovalRules, serverId?: string): Promise<RequestApprovalSettings> => {
        const response = await apiClient.put<RequestApprovalSettings>('/requests/approval', { mode, rules }, { serverId });
        return response.data;
    },

    getAccount: async (userId: string, serverId?: string): Promise<AccountRequestApprovalVM> => {
        const response = await apiClient.get<AccountRequestApprovalVM>(`/requests/approval/accounts/${userId}`, { serverId });
        return response.data;
    },

    // Null puts the account back on the server's rules.
    saveAccountRules: async (userId: string, customRules: RequestApprovalRules | null, serverId?: string): Promise<AccountRequestApprovalVM> => {
        const response = await apiClient.put<AccountRequestApprovalVM>(`/requests/approval/accounts/${userId}`, { customRules }, { serverId });
        return response.data;
    },

    check: async (request: CheckRequestApproval, serverId?: string): Promise<RequestDecision> => {
        const response = await apiClient.post<RequestDecision>('/requests/approval/check', request, { serverId });
        return response.data;
    },
};
