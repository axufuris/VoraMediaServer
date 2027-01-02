import { createContext, useContext } from 'react';
import type { DownloadGroupName } from '../../offline/downloadInfo';
import type { DownloadTarget } from '../../offline/downloadManager';

export interface DownloadRequest {
    id: string;
    title: string;
    ids?: string[];
    keeps?: DownloadGroupName;
    load: () => Promise<DownloadTarget[]>;
}

export const StartDownloadContext = createContext<((request: DownloadRequest) => void) | null>(null);

export const useStartDownload = (): ((request: DownloadRequest) => void) | null => useContext(StartDownloadContext);
