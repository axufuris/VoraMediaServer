import { apiClient } from '../client';

export type BackupCadence = 'Off' | 'Daily' | 'Weekly' | 'Monthly';
export type DayOfWeekName = 'Sunday' | 'Monday' | 'Tuesday' | 'Wednesday' | 'Thursday' | 'Friday' | 'Saturday';

export interface BackupSummaryVM {
    fileName: string;
    displayName?: string | null;
    createdAtUtc: string;
    fileSizeBytes: number;
    sectionCount: number;
    reason: string;
    voraServerVersion?: string | null;
    manifestReadable: boolean;
}

export interface BackupSectionVM {
    key: string;
    displayName: string;
    group: string;
    requiresExplicitConfirm: boolean;
    destructiveWarning?: string | null;
    sizeBytes: number;
    itemCount?: number | null;
}

export interface BackupManifestVM {
    fileName: string;
    schemaVersion: number;
    voraServerVersion: string;
    createdAtUtc: string;
    kind: string;
    reason: string;
    totalSizeBytes: number;
    sections: BackupSectionVM[];
    folders?: BackupFolderVM[];
}

export interface BackupFolderVM {
    path: string;
    usedBy: string[];
    existsHere: boolean;
    suggested?: string | null;
}

export interface BackupPathMapping {
    from: string;
    to: string;
}

export interface AvailableSectionVM {
    key: string;
    displayName: string;
    group: string;
    requiresExplicitConfirm: boolean;
    canGrowLarge: boolean;
    destructiveWarning?: string | null;
}

export interface BackupSectionEstimateVM {
    key: string;
    estimatedBytes: number;
    rowCount: number;
    failed: boolean;
}

export interface BackupSizeEstimateVM {
    estimatedAtUtc: string;
    overheadBytes: number;
    sections: BackupSectionEstimateVM[];
}

export interface BackupSettingsVM {
    autoBackupEnabled: boolean;
    cadence: BackupCadence;
    hour: number;
    minute: number;
    dayOfWeek: DayOfWeekName;
    dayOfMonth: number;
    maxToKeep: number;
    overrideDirectory?: string | null;
    effectiveDirectory: string;
    lastSuccessfulRunUtc?: string | null;
    nextScheduledRunUtc?: string | null;
    // The zone the times above are in, and the one they were set in.
    scheduleTimeZone?: string | null;
    setInTimeZone?: string | null;
    includedSectionKeys?: string[] | null;
    availableSections: AvailableSectionVM[];
}

export interface RestoreSectionResult {
    key: string;
    restored: boolean;
    rowsImported: number;
    rowsSkipped: number;
    warnings: string[];
    error?: string | null;
}

export interface RestoreBackupResult {
    success: boolean;
    error?: string | null;
    sections: RestoreSectionResult[];
}

export interface RestoreBackupRequest {
    sectionKeys: string[];
    acknowledgeAdminLoss: boolean;
    pathMappings: BackupPathMapping[];
}

export const backupsService = {
    list: async (serverId?: string): Promise<BackupSummaryVM[]> => {
        const response = await apiClient.get<BackupSummaryVM[]>('/admin/backups', { serverId });
        return response.data;
    },

    create: async (reason: string, serverId?: string): Promise<BackupSummaryVM> => {
        const response = await apiClient.post<BackupSummaryVM, { reason: string }>('/admin/backups', { reason }, { serverId });
        return response.data;
    },

    getSections: async (serverId?: string): Promise<AvailableSectionVM[]> => {
        const response = await apiClient.get<AvailableSectionVM[]>('/admin/backups/sections', { serverId });
        return response.data;
    },

    getSizeEstimate: async (refresh: boolean, serverId?: string): Promise<BackupSizeEstimateVM> => {
        const response = await apiClient.get<BackupSizeEstimateVM>('/admin/backups/sections/estimate', {
            serverId,
            params: { refresh }
        });
        return response.data;
    },

    getSettings: async (serverId?: string): Promise<BackupSettingsVM> => {
        const response = await apiClient.get<BackupSettingsVM>('/admin/backups/settings', { serverId });
        return response.data;
    },

    updateSettings: async (settings: BackupSettingsVM, serverId?: string): Promise<BackupSettingsVM> => {
        const response = await apiClient.put<BackupSettingsVM, BackupSettingsVM>('/admin/backups/settings', settings, { serverId });
        return response.data;
    },

    getManifest: async (fileName: string, serverId?: string): Promise<BackupManifestVM> => {
        const response = await apiClient.get<BackupManifestVM>(`/admin/backups/${encodeURIComponent(fileName)}/manifest`, { serverId });
        return response.data;
    },

    restore: async (fileName: string, request: RestoreBackupRequest, serverId?: string): Promise<RestoreBackupResult> => {
        const response = await apiClient.post<RestoreBackupResult, RestoreBackupRequest>(
            `/admin/backups/${encodeURIComponent(fileName)}/restore`,
            request,
            { serverId }
        );
        return response.data;
    },

    download: async (fileName: string, serverId?: string): Promise<Blob> => {
        const response = await apiClient.get<Blob>(`/admin/backups/${encodeURIComponent(fileName)}/download`, {
            serverId,
            responseType: 'blob'
        });
        return response.data;
    },

    deleteBackup: async (fileName: string, serverId?: string): Promise<void> => {
        await apiClient.delete(`/admin/backups/${encodeURIComponent(fileName)}`, { serverId });
    },

    upload: async (file: File, serverId?: string): Promise<BackupSummaryVM> => {
        const form = new FormData();
        form.append('file', file);
        const response = await apiClient.post<BackupSummaryVM, FormData>('/admin/backups/upload', form, {
            serverId,
            headers: { 'Content-Type': 'multipart/form-data' }
        });
        return response.data;
    }
};
