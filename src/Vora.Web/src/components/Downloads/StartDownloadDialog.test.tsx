import { cleanup, render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, describe, expect, it, vi } from 'vitest';
import type { DownloadChoice, DownloadQuality, PreparedDownload } from '../../api/Downloads/downloadService';
import type { DownloadTarget } from '../../offline/downloadManager';
import StartDownloadDialog from './StartDownloadDialog';

const mocks = vi.hoisted(() => ({ prepareDownloads: vi.fn(), keepShow: vi.fn(() => Promise.resolve()), startDownloads: vi.fn(() => Promise.resolve()), here: new Set<string>() }));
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

    const choice = (quality: DownloadQuality, gb: number, change: Partial<DownloadChoice> = {}): DownloadChoice => ({ quality, sizeBytes: gb * 1024 ** 3, isEstimate: quality !== 'Original', playsHere: true, ...change });
    const film = (id: string): DownloadTarget => ({ id, type: 'Episode', title: id });

    it('offers the qualities of an episode list and asks the server for a smaller copy only once it is chosen', async () => {
        const [big, small] = [film('big'), film('small')];
        const asItIs = answer(small, { status: 'Choices', choices: [choice('Original', 1)] });
        mocks.prepareDownloads.mockResolvedValueOnce([answer(big, { status: 'Choices', choices: [choice('Original', 24), choice('P1080', 7), choice('P720', 3)] }), asItIs]);
        show([big, small]);

        expect(await screen.findByRole('radio', { name: 'Original · 25 GB' })).toBeChecked();
        expect(screen.getByText('2 episodes · 50 GB free')).toBeTruthy();
        await userEvent.click(screen.getByRole('radio', { name: '720p · about 4 GB' }));
        expect(mocks.prepareDownloads.mock.calls).toEqual([[[big, small], true]]);

        const copy = answer({ ...big, quality: 'P720' }, { status: 'Preparing' });
        const file = answer(small);
        mocks.prepareDownloads.mockResolvedValueOnce([copy, file]);
        await userEvent.click(screen.getByRole('button', { name: 'Download' }));
        expect(mocks.prepareDownloads).toHaveBeenLastCalledWith([{ ...big, quality: 'P720' }, { ...small, quality: 'Original' }]);
        expect(mocks.startDownloads).toHaveBeenCalledWith([copy, file]);
    });

    it('starts on the best quality that plays here, and says what the server could not make', async () => {
        mocks.prepareDownloads.mockResolvedValueOnce([answer(film('big'), { choices: [choice('Original', 24, { playsHere: false }), choice('P1080', 7)] })]);
        show([film('big')]);
        expect(await screen.findByRole('radio', { name: /1080p/ })).toBeChecked();
        expect(screen.getByText('May not play on this device')).toBeTruthy();

        mocks.prepareDownloads.mockResolvedValueOnce([answer(film('big'), { status: 'NotPossible', problem: 'There is no room for it.' })]);
        await userEvent.click(screen.getByRole('button', { name: 'Download' }));
        expect(await screen.findByText('There is no room for it.')).toBeTruthy();
        expect(mocks.startDownloads).not.toHaveBeenCalled();
    });

    it('keeps the next episodes of a show, also when they are all here already', async () => {
        mocks.here.add('a');
        const keeps = { id: 'show', title: 'Lantern Row' };
        render(<StartDownloadDialog request={{ ...keeps, keeps, load: () => Promise.resolve([film('a')]) }} onStarted={vi.fn()} onClose={vi.fn()} />);
        expect(await screen.findByText('Nothing to download right now.')).toBeTruthy();
        await userEvent.click(screen.getByRole('button', { name: 'Keep' }));
        expect(mocks.keepShow).toHaveBeenCalledWith(keeps, 'Original');
    });

    it('says so when all of it is here', async () => {
        mocks.here.add('a');
        show([song('a')]);
        expect(await screen.findByText('Everything in it is already downloaded or on its way.')).toBeTruthy();
        expect(screen.queryByRole('button', { name: 'Download' })).toBeNull();
    });
});
