import { apiClient, sendWhileLeaving } from '../client';
import type { LiveVideoLimits } from '../../utils/liveVideoLimits';

export const timeshiftService = {
    // limits: what the player takes, sent for a TV channel. A radio start is the channel alone.
    startTimeshift: async (channelId: string, serverId?: string, limits?: LiveVideoLimits): Promise<{ url: string }> => {
        const response = await apiClient.post<{ url: string }>('/iptv/timeshift/start', { channelId, ...limits }, { serverId });
        return response.data;
    },

    stopTimeshift: async (serverId?: string): Promise<void> => {
        await apiClient.post('/iptv/timeshift/stop', {}, { serverId });
    },

    stopTimeshiftBeacon: (serverId?: string): void => sendWhileLeaving('POST', '/iptv/timeshift/stop', {}, serverId),

    pingTimeshift: async (serverId?: string): Promise<void> => {
        await apiClient.post('/iptv/timeshift/ping', {}, { serverId });
    }
};
