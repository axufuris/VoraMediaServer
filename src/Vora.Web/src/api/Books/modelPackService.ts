import { apiClient } from '../client';

export interface ModelPackFile {
    fileName: string;
    sizeBytes: number;
    sha256: string;
    address: string;
}

export interface ModelPack {
    id: string;
    sizeBytes: number;
    folder: string;
    isReady: boolean;
    hasFiles: boolean;
    progress?: number | null;
    error?: string | null;
    files: ModelPackFile[];
}

export const modelPackService = {
    list: async (serverId?: string): Promise<ModelPack[]> => (await apiClient.get<ModelPack[]>('/read-along/packs', { serverId })).data,

    download: async (packId: string, serverId?: string): Promise<void> => {
        await apiClient.post(`/read-along/packs/${packId}/download`, undefined, { serverId });
    },

    remove: async (packId: string, serverId?: string): Promise<void> => {
        await apiClient.delete(`/read-along/packs/${packId}`, { serverId });
    },
};
