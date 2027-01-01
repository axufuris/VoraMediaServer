import { apiClient } from '../client';

export interface ProfileWithHours {
    profileId: string;
    profileName: string;
    accountId: string;
    accountName: string;
}

export interface AllowedHoursNoticeVM {
    profiles: ProfileWithHours[];
    timeZone: string;
}

export const allowedHoursNoticeService = {
    get: async (serverId?: string): Promise<AllowedHoursNoticeVM> => {
        const response = await apiClient.get<AllowedHoursNoticeVM>('/settings/allowed-hours-notice', { serverId });
        return response.data;
    },
    dismiss: async (serverId?: string): Promise<void> => {
        await apiClient.delete('/settings/allowed-hours-notice', { serverId });
    },
};
