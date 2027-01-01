import { apiClient } from '../client';

export interface ReadingNow {
    itemId: string;
    kind: 'Audiobook' | 'EBook' | 'Comic';
    title: string;
    detail?: string | null;
    coverUrl?: string | null;
    profileId: string;
    userName: string;
    clientName?: string | null;
    deviceName?: string | null;
    progress: number;
    page?: number | null;
    pageCount?: number | null;
    chapter?: string | null;
    positionSeconds?: number | null;
    lengthSeconds?: number | null;
    playbackSpeed?: number | null;
    isReadAlong: boolean;
    voice?: string | null;
    lastActiveAt: string;
}

export interface ReaderProblem {
    kind: 'chapter' | 'page' | 'narration' | 'audio' | 'reader' | 'open';
    message: string;
    itemId: string;
    position?: string;
}

export const readingActivityService = {
    getNow: async (serverId?: string): Promise<ReadingNow[]> =>
        (await apiClient.get<ReadingNow[]>('/reading/now', { serverId })).data,

    report: (problem: ReaderProblem, serverId?: string): void => {
        apiClient.post('/reading/errors', problem, { serverId }).catch(error => console.warn('Failed to report a problem to the server', error));
    },
};
