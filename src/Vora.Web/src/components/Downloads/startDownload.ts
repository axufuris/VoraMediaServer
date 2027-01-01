import { createContext, useContext } from 'react';
import type { DownloadTarget } from '../../offline/downloadManager';

export const StartDownloadContext = createContext<((target: DownloadTarget) => void) | null>(null);

export const useStartDownload = (): ((target: DownloadTarget) => void) | null => useContext(StartDownloadContext);
