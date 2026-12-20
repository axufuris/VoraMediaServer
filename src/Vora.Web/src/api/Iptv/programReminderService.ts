import { apiClient } from '../client';
import type { IptvChannelVM } from './iptvAdminService';

export interface ProgramReminderVM {
    id: string;
    channel: IptvChannelVM;
    programId: string;
    title: string;
    startTime: string;
    endTime: string;
    notifiedAt?: string | null;
}

export const programReminderService = {
    list: async (serverId?: string): Promise<ProgramReminderVM[]> => {
        const response = await apiClient.get<ProgramReminderVM[]>('/iptv/reminders', { serverId });
        return response.data;
    },

    add: async (channelId: string, programId: string, serverId?: string): Promise<ProgramReminderVM> => {
        const response = await apiClient.post<ProgramReminderVM>('/iptv/reminders', { channelId, programId }, { serverId });
        return response.data;
    },

    remove: async (reminderId: string, serverId?: string): Promise<void> => {
        await apiClient.delete(`/iptv/reminders/${reminderId}`, { serverId });
    },
};
