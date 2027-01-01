import { forgetEveryDownload } from './downloadManager';
import { downloadsBridge } from './offlineMode';

export const SIGN_OUT_REMOVES = 'This also removes your downloads.';

export const hasDownloadsHere = async (): Promise<boolean> =>
    (await downloadsBridge()?.profiles().catch(() => []) ?? []).length > 0;

export const forgetDownloads = (): Promise<void> =>
    forgetEveryDownload().catch(error => console.error('Failed to remove the downloads', error));
