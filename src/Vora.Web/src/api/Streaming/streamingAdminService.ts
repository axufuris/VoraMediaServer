import { apiClient } from '../client';

export interface NowPlayingSession {
    sessionId: string;
    mediaId: string;
    title: string;
    tvShowTitle?: string;
    seasonNumber?: number;
    episodeNumber?: number;
    endEpisodeNumber?: number;
    posterUrl?: string;
    durationSeconds: number;
    clientName: string;
    deviceName: string;
    deviceType: string;
    ipAddress: string;
    strategy: string;
    videoStrategy: string;
    audioStrategy: string;
    subtitleStrategy: string;
    container: string;
    videoCodec: string;
    audioCodec: string;
    targetAudioChannels: number;
    quality: string;
    bandwidthKbps: number;
    currentPosition: number;
    isPaused: boolean;
    userName: string;
    resolution?: string;
    hdrType?: string;
    outputResolution?: string;
    outputHdrType?: string;
    originalContainer?: string;
    originalVideoCodec?: string;
    originalAudioCodec?: string;
    originalAudioChannels?: number;
    originalSubtitleCodec?: string;
    decisionLog?: string;
}

// Container: the container's memory as docker stats shows it. Process: one process's
// working set. Processes: PostgreSQL's processes on the same Windows computer.
// SharedMemory: only PostgreSQL's shared memory, when its user may read nothing more.
export type MemorySource = 'Container' | 'Process' | 'Processes' | 'SharedMemory';

export interface SystemStats {
    cpuUsagePercentage: number;
    ramUsageGb: number;
    serverMemoryBytes?: number;
    serverMemorySource?: MemorySource;
    databaseMemoryBytes?: number | null;
    databaseMemorySource?: MemorySource | null;
    totalMemoryBytes?: number;
    diskTotalBytes: number;
    diskFreeBytes: number;
    appStorageBytes?: number | null;
    databaseBytes?: number | null;
    appStorageMeasuredAt?: string | null;
}

export const streamingAdminService = {
    getNowPlaying: async (serverId?: string) => {
        const res = await apiClient.get<NowPlayingSession[]>('/streaming/admin/now-playing', { serverId });
        return res.data;
    },
    getSystemStats: async (serverId?: string) => {
        const res = await apiClient.get<SystemStats>('/streaming/admin/system-stats', { serverId });
        return res.data;
    },
    sendCommand: async (sessionId: string, command: 'play' | 'pause' | 'stop', message?: string, serverId?: string) => {
        await apiClient.post(`/streaming/admin/sessions/${sessionId}/command`, { command, message }, { serverId });
    }
};