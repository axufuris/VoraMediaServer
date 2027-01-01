import { cleanup, render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, describe, expect, it, vi } from 'vitest';
import type { PreparedDownload } from '../../api/Downloads/downloadService';
import type { DownloadTarget } from '../../offline/downloadManager';
import StartDownloadDialog from './StartDownloadDialog';

const mocks = vi.hoisted(() => ({ prepareDownloads: vi.fn(), startDownloads: vi.fn(() => Promise.resolve()), here: new Set<string>() }));
vi.mock('../../offline/downloadManager', () => ({ ...mocks, findDownload: (id: string) => (mocks.here.has(id) ? {} : undefined), isQueued: () => false }));
vi.mock('./useDownloads', () => ({ useDownloads: () => ({ space: { freeBytes: 50 * 1024 ** 3, usedBytes: 0, limitBytes: null } }) }));

const song = (id: string): DownloadTarget => ({ id, type: 'Track', title: id });
const answer = (target: DownloadTarget, change: Partial<PreparedDownload> = {}) => ({
    target,
    prepared: { kind: 'Media', id: target.id, type: 'Track', status: 'Ready', version: '1', totalBytes: 10 * 1024 ** 2, isEstimate: false, retryAfterSeconds: null, progress: null, problem: null, files: [], ...change },
});
const show = (songs: DownloadTarget[]) => render(<StartDownloadDialog request={{ id: 'album', title: 'Low Tide', load: () => Promise.resolve(songs) }} onStarted={vi.fn()} onClose={vi.fn()} />);

describe('the dialog that starts a download', () => {
    afterEach(() => {
        cleanup();
        vi.clearAllMocks();
        mocks.here.clear();
    });

    it('sums the songs of an album that are not here yet and starts only those that can be saved', async () => {
        const songs = ['a', 'b', 'c', 'd'].map(song);
        mocks.here.add('a');
        const chosen = [answer(songs[1]), answer(songs[2])];
        mocks.prepareDownloads.mockResolvedValue([...chosen, answer(songs[3], { status: 'NotPossible', problem: 'The file is gone.' })]);
        show(songs);

        expect(await screen.findByText('2 songs · 20 MB · 50 GB free')).toBeTruthy();
        expect(screen.getByText("1 of them can't be downloaded.")).toBeTruthy();
        expect(mocks.prepareDownloads).toHaveBeenCalledWith(songs.slice(1));
        await userEvent.click(screen.getByRole('button', { name: 'Download' }));
        expect(mocks.startDownloads).toHaveBeenCalledWith(chosen);
    });

    it('says so when all of it is here', async () => {
        mocks.here.add('a');
        show([song('a')]);
        expect(await screen.findByText('Everything in it is already downloaded or on its way.')).toBeTruthy();
        expect(screen.queryByRole('button', { name: 'Download' })).toBeNull();
    });
});
