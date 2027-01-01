import { apiClient, getResponseStatus } from '../client';

export interface ServerUpdateAttemptVM {
    from: string;
    to: string;
    at: string;
    succeeded: boolean;
}

export type AutomaticUpdateOutcome = 'Installing' | 'Installed' | 'Failed';

export interface AutomaticUpdateAttemptVM {
    version: string;
    at: string;
    outcome: AutomaticUpdateOutcome;
    failure?: string | null;
}

export interface AutomaticUpdateVM {
    enabled: boolean;
    windowStart: string;
    windowEnd: string;
    timeZone?: string;
    lastAttempt?: AutomaticUpdateAttemptVM | null;
}

export interface AutomaticUpdateSettings {
    enabled: boolean;
    windowStart: string;
    windowEnd: string;
}

export interface ServerUpdateStatusVM {
    currentVersion: string;
    availableVersion?: string | null;
    releasePage?: string | null;
    notes?: string | null;
    checkedAt?: string | null;
    checkProblem?: string | null;
    bundledDatabase: boolean;
    updating: boolean;
    stage?: string | null;
    failure?: string | null;
    lastAttempt?: ServerUpdateAttemptVM | null;
    updateLogFolder: string;
    automatic: AutomaticUpdateVM;
}

export type ServerUpdateOutcome = 'Started' | 'Busy' | 'NoUpdate' | 'AlreadyUpdating';

export interface ServerUpdateApplyVM {
    outcome: ServerUpdateOutcome;
    activeStreams: number;
    liveTvSessions: number;
    recordings: number;
    runningTasks: number;
    status: ServerUpdateStatusVM;
}

async function unlessMissing<T>(request: () => Promise<T>): Promise<T | null> {
    try {
        return await request();
    } catch (err: unknown) {
        if (getResponseStatus(err) === 404) return null;
        throw err;
    }
}

export const serverUpdateService = {
    getStatus: (serverId?: string): Promise<ServerUpdateStatusVM | null> =>
        unlessMissing(async () => (await apiClient.get<ServerUpdateStatusVM>('/system/update', { serverId })).data),

    check: (serverId?: string): Promise<ServerUpdateStatusVM | null> =>
        unlessMissing(async () => (await apiClient.post<ServerUpdateStatusVM>('/system/update/check', {}, { serverId })).data),

    apply: (confirmBusy: boolean, serverId?: string): Promise<ServerUpdateApplyVM | null> =>
        unlessMissing(async () => (await apiClient.post<ServerUpdateApplyVM>('/system/update/apply', { confirmBusy }, { serverId })).data),

    saveAutomatic: (settings: AutomaticUpdateSettings, serverId?: string): Promise<ServerUpdateStatusVM | null> =>
        unlessMissing(async () => (await apiClient.put<ServerUpdateStatusVM>('/system/update/automatic', settings, { serverId })).data),
};
