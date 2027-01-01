import { apiClient } from '../client';

export type ReadAlongStatus = 'NotMade' | 'Ready' | 'NoMatch' | 'Failed' | 'Waiting' | 'Making';

export interface BookReadAlong {
    status: ReadAlongStatus;
    progress?: number | null;
    coverage?: number | null;
    mayBeAnotherEdition: boolean;
    canBeMade: boolean;
    isOffForLibrary: boolean;
    error?: string | null;
}

export interface SpeechModel {
    id: string;
    fileName: string;
    sizeBytes: number;
    sha256: string;
    address: string;
    isDownloaded: boolean;
}

export interface ReadAlongProblem {
    ebookId: string;
    audiobookId: string;
    title: string;
    narrators?: string | null;
    status: ReadAlongStatus;
    coverage?: number | null;
    error?: string | null;
}

export interface ReadAlongOverview {
    isOn: boolean;
    canListen: boolean;
    model: string;
    modelsFolder: string;
    models: SpeechModel[];
    books: number;
    ready: number;
    waiting: number;
    failed: number;
    problems: ReadAlongProblem[];
}

export interface CarriedPlace {
    positionSeconds: number;
    locator?: string | null;
    progress: number;
    isExact: boolean;
    readAt: string;
}

export const readAlongService = {
    placeFrom: async (bookId: string, otherBookId: string, serverId?: string): Promise<CarriedPlace> =>
        (await apiClient.get<CarriedPlace>(`/books/${bookId}/place-from/${otherBookId}`, { serverId })).data,

    getOverview: async (serverId?: string): Promise<ReadAlongOverview> =>
        (await apiClient.get<ReadAlongOverview>('/read-along', { serverId })).data,

    saveSettings: async (isOn: boolean, model: string, serverId?: string): Promise<ReadAlongOverview> =>
        (await apiClient.put<ReadAlongOverview>('/read-along', { isOn, model }, { serverId })).data,

    retryFailed: async (serverId?: string): Promise<void> => {
        await apiClient.post('/read-along/retry', undefined, { serverId });
    },

    removeModel: async (modelId: string, serverId?: string): Promise<void> => {
        await apiClient.delete(`/read-along/models/${modelId}`, { serverId });
    },

    make: async (ebookId: string, audiobookId: string, serverId?: string): Promise<void> => {
        await apiClient.post(`/books/${ebookId}/read-along/${audiobookId}`, undefined, { serverId });
    },

    removeFilesBesideBooks: async (libraryId: string, serverId?: string): Promise<number> =>
        (await apiClient.post<{ removed: number }>(`/libraries/${libraryId}/read-along-files/remove`, undefined, { serverId })).data.removed,

    link: async (bookId: string, otherBookId: string, serverId?: string): Promise<void> => {
        await apiClient.post(`/books/${bookId}/link`, { otherBookId }, { serverId });
    },

    unlink: async (bookId: string, serverId?: string): Promise<void> => {
        await apiClient.delete(`/books/${bookId}/link`, { serverId });
    },
};
