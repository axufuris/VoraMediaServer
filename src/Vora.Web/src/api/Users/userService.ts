import { apiClient, createDirectClient } from '../client';
import type { UserProfileVM } from './profileService';

export interface UserVM {
    id: string;
    email: string;
    displayName: string;
    isAdmin: boolean;
    hasAllLibraryAccess: boolean;
    allowedLibraryIds: string[];
    canRequestMedia: boolean;
    autoApproveRequests: boolean;
    enableAiRecommendations: boolean;
    emailNotifyOnRequestAvailable: boolean;
    hasAllIptvAccess: boolean;
    allowedIptvPlaylistIds: string[];
    canRecordLiveTv: boolean;
    dvrStorageQuotaBytes: number;
    canTimeshiftIptv: boolean;
    canAddCustomPodcastFeeds: boolean;
    hasPassword?: boolean;
    signInProviders?: string[];
    isDisabled?: boolean;
    disabledAt?: string | null;
    lastActiveAt?: string | null;
    profiles: UserProfileVM[];
}

export interface UserProfileHistoryDto {
    sessionId: string;
    title: string;
    tvShowTitle?: string;
    seasonNumber?: number;
    episodeNumber?: number;
    releaseYear?: number;
    type: string;
    contentRating?: string;
    durationMinutes: number;
    pausedMinutes: number;
    timeStarted: string;
    timeStopped?: string;
    profileId: string;
    profileName: string;
    isGrouped: boolean;
    subSessions?: UserProfileHistoryDto[];
}

export const userService = {
    getAllUsers: async (serverId?: string): Promise<UserVM[]> => {
        const response = await apiClient.get<UserVM[]>('/users', { serverId });
        return response.data;
    },
    // Admin only. Adds an account directly, whatever the registration mode; the
    // account gets a first profile named after it. 409 when the email is taken.
    createUser: async (email: string, displayName: string, password: string, serverId?: string): Promise<{ id: string }> => {
        const response = await apiClient.post<{ id: string }>('/users', { email, displayName, password }, { serverId });
        return response.data;
    },

    // Admin only. An account with no password: the person signs in through a provider,
    // and it links on their first verified sign-in with the same email.
    createSsoOnlyUser: async (email: string, displayName: string, serverId?: string): Promise<{ id: string }> => {
        const response = await apiClient.post<{ id: string }>('/users', { email, displayName, ssoOnly: true }, { serverId });
        return response.data;
    },

    getUserAccount: async (userId: string, serverId?: string): Promise<UserVM> => {
        const response = await apiClient.get<UserVM>(`/users/${userId}`, { serverId });
        return response.data;
    },

    updateAccount: async (userId: string, email: string, displayName: string, newPassword?: string, emailNotifyOnRequestAvailable?: boolean, serverId?: string): Promise<{ emailVerificationSent: boolean }> => {
        const response = await apiClient.put<{ emailVerificationSent: boolean }>(`/users/${userId}`, { email, displayName, newPassword, emailNotifyOnRequestAvailable }, { serverId });
        return response.data ?? { emailVerificationSent: false };
    },

    updateUserAccess: async (userId: string, hasAllLibraryAccess: boolean, allowedLibraryIds: string[], canRequestMedia: boolean, autoApproveRequests: boolean, enableAiRecommendations: boolean, hasAllIptvAccess: boolean, allowedIptvPlaylistIds: string[], canRecordLiveTv: boolean, dvrStorageQuotaBytes: number, canTimeshiftIptv: boolean, canAddCustomPodcastFeeds: boolean, serverId?: string): Promise<void> => {
        await apiClient.put(`/users/${userId}/access`, {
            hasAllLibraryAccess, allowedLibraryIds, canRequestMedia, autoApproveRequests,
            enableAiRecommendations, hasAllIptvAccess, allowedIptvPlaylistIds,
            canRecordLiveTv, dvrStorageQuotaBytes, canTimeshiftIptv, canAddCustomPodcastFeeds
        }, { serverId });
    },

    // Admin only. A turned-off account keeps its profiles, history and settings but can't
    // sign in, and every session it has ends. 400 for the admin's own account.
    disableUser: async (userId: string, serverId?: string): Promise<void> => {
        await apiClient.post(`/users/${userId}/disable`, null, { serverId });
    },

    enableUser: async (userId: string, serverId?: string): Promise<void> => {
        await apiClient.post(`/users/${userId}/enable`, null, { serverId });
    },

    // Admin only. Removes the account with its profiles, history, ratings and devices.
    deleteUser: async (userId: string, serverId?: string): Promise<void> => {
        await apiClient.delete(`/users/${userId}`, { serverId });
    },

    // Admin only. Signs the account out everywhere; 400 when shorter than 8 characters.
    setPassword: async (userId: string, newPassword: string, serverId?: string): Promise<void> => {
        await apiClient.put(`/users/${userId}/password`, { newPassword }, { serverId });
    },

    // Admin only. 409 when email isn't set up on the server.
    sendPasswordReset: async (userId: string, serverId?: string): Promise<void> => {
        await apiClient.post(`/users/${userId}/password-reset-email`, null, { serverId });
    },

    getPlayHistory: async (userId: string, profileId: string | null, page: number, pageSize: number, search: string, typeFilter: string, serverId?: string): Promise<{ data: UserProfileHistoryDto[], total: number }> => {
        const response = await apiClient.get<{ data: UserProfileHistoryDto[], total: number }>(`/users/${userId}/play-history`, {
            params: { profileId, page, pageSize, search, typeFilter },
            serverId
        });
        return response.data;
    },

    getUserAccountWithToken: async (baseUrl: string, token: string, userId: string): Promise<UserVM> => {
        const client = createDirectClient(baseUrl, token);
        const response = await client.get<UserVM>(`/users/${userId}`);
        return response.data;
    }
};
