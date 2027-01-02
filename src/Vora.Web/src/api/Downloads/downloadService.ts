import { apiClient, tokenClaimsForServer } from '../client';

export type DownloadKind = 'Media' | 'PodcastEpisode' | 'Recording';
export type DownloadQuality = 'Original' | 'P1080' | 'P720';
export type DownloadStatus = 'Ready' | 'Preparing' | 'Choices' | 'NotPossible' | 'NotFound';
export type DownloadRole = 'Package' | 'Audio' | 'Video' | 'Subtitle' | 'Cover' | 'Backdrop';
export type CheckedState = 'Ok' | 'NotAllowed' | 'Gone' | 'Newer';
export type ProgressAction = 'Place' | 'Finished' | 'Unfinished' | 'Played' | 'Bookmark' | 'Annotation';
export type ProgressState = 'Saved' | 'Older' | 'NotFound' | 'Invalid';

export interface DownloadItem {
    kind: DownloadKind;
    id: string;
    versionId?: string | null;
    quality?: DownloadQuality;
}

export interface PreparedFile {
    role: DownloadRole;
    name: string;
    url: string;
    sizeBytes: number | null;
    contentType: string | null;
    partIndex?: number | null;
    startSeconds?: number | null;
    durationSeconds?: number | null;
    language?: string | null;
    label?: string | null;
    isForced?: boolean;
    isHearingImpaired?: boolean;
}

export interface DownloadChoice {
    quality: DownloadQuality;
    sizeBytes: number;
    isEstimate: boolean;
    playsHere: boolean | null;
}

export interface PreparedDownload {
    kind: DownloadKind;
    id: string;
    type: string | null;
    status: DownloadStatus;
    version: string | null;
    totalBytes: number | null;
    isEstimate: boolean;
    retryAfterSeconds: number | null;
    progress: number | null;
    problem: string | null;
    files: PreparedFile[];
    choices?: DownloadChoice[] | null;
}

export interface CheckedDownload {
    kind: DownloadKind;
    id: string;
    state: CheckedState;
}

export interface OpenTime {
    from: string;
    until: string;
}

export interface DownloadCheck {
    allowed: boolean;
    removeAll: boolean;
    deviceKey: string | null;
    validForSeconds: number | null;
    bestQuality?: DownloadQuality;
    openTimes?: OpenTime[] | null;
    items: CheckedDownload[];
}

export interface DownloadProgress {
    key: string;
    kind: DownloadKind;
    id: string;
    action: ProgressAction;
    secondsAgo: number;
    startedSecondsAgo?: number;
    deviceName: string;
    positionSeconds?: number;
    playedSeconds?: number;
    completed?: boolean;
    locator?: string;
    progress?: number;
    pageIndex?: number;
    note?: string | null;
    annotationKind?: string;
    quotedText?: string | null;
    color?: string | null;
}

export interface ProgressResult {
    key: string;
    state: ProgressState;
}

const AUDIO_FORMATS = ['mp3', 'm4a', 'm4b', 'flac', 'ogg', 'opus'];

// The server answers an account's own sign-in as one that may save nothing, and every download here would go.
function requireProfile(profileId: string, serverId?: string): void {
    const signedIn = tokenClaimsForServer(serverId)?.sub;
    if (typeof signedIn !== 'string' || signedIn.toLowerCase() !== profileId.toLowerCase()) throw new Error('This profile is not signed in.');
}

export const downloadService = {
    check: async (profileId: string, deviceKey: string | null, items: { kind: DownloadKind; id: string; version: string | null }[], serverId?: string): Promise<DownloadCheck> => {
        requireProfile(profileId, serverId);
        return (await apiClient.post<DownloadCheck>('/downloads/check', { deviceKey, items }, { serverId })).data;
    },

    prepare: async (profileId: string, items: DownloadItem[], serverId?: string, onlyChoices = false): Promise<PreparedDownload[]> => {
        requireProfile(profileId, serverId);
        return (await apiClient.post<{ items: PreparedDownload[] }>('/downloads/prepare', { items, audioFormats: AUDIO_FORMATS, onlyChoices }, { serverId })).data.items;
    },

    sendProgress: async (profileId: string, entries: DownloadProgress[], serverId?: string): Promise<ProgressResult[]> => {
        requireProfile(profileId, serverId);
        return (await apiClient.post<{ results: ProgressResult[] }>('/downloads/progress', { entries }, { serverId })).data.results;
    },
};
