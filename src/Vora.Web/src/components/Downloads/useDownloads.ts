import { useSyncExternalStore } from 'react';
import { getDownloads, subscribeDownloads, type DownloadsState } from '../../offline/downloadManager';

export const useDownloads = (): DownloadsState => useSyncExternalStore(subscribeDownloads, getDownloads);
