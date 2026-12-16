import { apiClient, getResponseStatus } from '../client';

export interface ServerUpdateAttemptVM {
    from: string;
    to: string;
    at: string;
    succeeded: boolean;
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
}

export type ServerUpdateOutcome = 'Started' | 'Busy' | 'NoUpdate' | 'AlreadyUpdating';

export interface ServerUpdateApplyVM {
    outcome: ServerUpdateOutcome;
    activeStreams: number;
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
};
