import { apiClient } from '../client';

export type UnusedFileKind =
    | 'Artwork'
    | 'ProfilePictures'
    | 'ScrubThumbnails'
    | 'DownloadedSubtitles'
    | 'OriginalArtworkCache'
    | 'SubtitleCache'
    | 'ConvertedBooks'
    | 'ReadAlong'
    | 'RemovedPlugins'
    | 'UnfinishedFiles'
    | 'Recordings';

export interface UnusedFileGroupVM {
    kind: UnusedFileKind;
    folder: string;
    files: number;
    bytes: number;
    removable: boolean;
    examples: string[];
}

export interface UnusedFilesReportVM {
    scannedAt: string;
    removed: boolean;
    removableFiles: number;
    removableBytes: number;
    groups: UnusedFileGroupVM[];
}

export type AppStorageKind =
    | 'Artwork'
    | 'PosterOverlays'
    | 'ResizedArtworkCache'
    | 'OriginalArtworkCache'
    | 'ProfilePictures'
    | 'ScrubThumbnails'
    | 'DownloadedSubtitles'
    | 'SubtitleCache'
    | 'ConvertedBooks'
    | 'ComicPages'
    | 'ReadAlong'
    | 'SpeechModels'
    | 'OfflineCopies'
    | 'ActiveTranscodes'
    | 'LiveTvBuffer'
    | 'MusicAudioCache'
    | 'DvrRecordings'
    | 'Backups'
    | 'Logs'
    | 'Plugins'
    | 'GuideCache'
    | 'AudioFingerprints'
    | 'EncryptionKeys'
    | 'Other';

export interface AppStorageCategoryVM {
    kind: AppStorageKind;
    folder?: string | null;
    files: number;
    bytes: number;
}

export interface AppStorageUsageVM {
    measuredAt: string;
    applicationBytes: number;
    databaseBytes?: number | null;
    categories: AppStorageCategoryVM[];
}

export const maintenanceService = {
    scanUnusedFiles: async (serverId?: string): Promise<UnusedFilesReportVM> => {
        const response = await apiClient.get<UnusedFilesReportVM>('/admin/maintenance/unused-files', { serverId });
        return response.data;
    },

    removeUnusedFiles: async (serverId?: string): Promise<void> => {
        await apiClient.post<void>('/admin/maintenance/unused-files/remove', undefined, { serverId });
    },

    getStorageUsage: async (refresh: boolean, serverId?: string): Promise<AppStorageUsageVM> => {
        const response = await apiClient.get<AppStorageUsageVM>('/admin/maintenance/storage-usage', { params: refresh ? { refresh: true } : undefined, serverId });
        return response.data;
    },
};
