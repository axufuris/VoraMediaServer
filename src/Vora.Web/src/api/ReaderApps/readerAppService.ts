import { apiClient } from '../client';

export interface ReaderAppKey {
    id: string;
    name: string;
    prefix: string;
    createdAt: string;
    lastUsedAt: string | null;
    lastUsedFrom: string | null;
}

export interface ReaderApps {
    catalogPath: string;
    syncPath: string;
    canDownload: boolean;
    keys: ReaderAppKey[];
}

export interface CreatedReaderAppKey {
    key: ReaderAppKey;
    secret: string;
}

export const readerAppService = {
    get: async (serverId?: string): Promise<ReaderApps> => {
        const response = await apiClient.get<ReaderApps>('/reader-apps', { serverId });
        return response.data;
    },

    createKey: async (name: string, serverId?: string): Promise<CreatedReaderAppKey> => {
        const response = await apiClient.post<CreatedReaderAppKey>('/reader-apps/keys', { name }, { serverId });
        return response.data;
    },

    removeKey: async (id: string, serverId?: string): Promise<void> => {
        await apiClient.delete(`/reader-apps/keys/${encodeURIComponent(id)}`, { serverId });
    },
};
