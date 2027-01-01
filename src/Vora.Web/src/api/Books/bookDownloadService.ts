import { apiClient, tokenClaimsForServer } from '../client';
import { serverAddress } from '../../utils/serverAddress';

export interface BookDownloadFile {
    id: string;
    format: string;
    sizeBytes: number;
    hasEpubCopy: boolean;
    canSend: boolean;
}

export interface EReader {
    isEmailReady: boolean;
    address: string | null;
    sentFrom: string | null;
}

export interface BookDownloads {
    title: string;
    files: BookDownloadFile[];
    eReader: EReader;
}

// Making an EPUB of a Kindle book, and handing a large file to the mail
// server, both take longer than an ordinary request.
const SLOW_MS = 10 * 60 * 1000;

export const bookDownloadService = {
    isAllowed: (serverId?: string): boolean => tokenClaimsForServer(serverId)?.canDownloadBookFiles === 'True',

    get: async (itemId: string, serverId?: string): Promise<BookDownloads> =>
        (await apiClient.get<BookDownloads>(`/book-downloads/${itemId}`, { serverId })).data,

    getUrl: async (itemId: string, fileId: string, asEpub: boolean, serverId?: string): Promise<string> => {
        const { data } = await apiClient.get<{ url: string }>(`/book-downloads/${itemId}/${fileId}/url`, { params: asEpub ? { epub: true } : {}, serverId, timeout: SLOW_MS });
        return serverAddress(data.url, serverId);
    },

    send: async (itemId: string, fileId: string, serverId?: string): Promise<void> => {
        await apiClient.post(`/book-downloads/${itemId}/${fileId}/send`, undefined, { serverId, timeout: SLOW_MS });
    },

    saveEReader: async (address: string | null, serverId?: string): Promise<EReader> =>
        (await apiClient.put<EReader>('/book-downloads/e-reader', { address }, { serverId })).data,
};
