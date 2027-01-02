import { afterEach, describe, expect, it, vi } from 'vitest';
import { AxiosError } from 'axios';
import { apiClient, sendWhileLeaving } from '../api/client';
import type { SavedDownload } from '../desktop/desktopBridge';
import { BOOK, bookInfo, fakeDownloads, OTHER, PROFILE, savedDownload, type FakeDownloads } from '../test/fakeDownloads';
import { serverVault } from '../utils/serverVault';
import { closeDownloads, openDownloads } from './downloadManager';

vi.mock('../api/Downloads/downloadService', () => ({ downloadService: {} }));

async function openWith(download: SavedDownload, texts?: Record<string, object>): Promise<FakeDownloads> {
    const fake = fakeDownloads();
    fake.put(download, texts);
    serverVault.addOrUpdateServer({ id: 'home', name: 'Home', url: window.location.origin, token: 'tok', profileId: PROFILE, isAdmin: false });
    serverVault.setActiveServerId('home');
    await openDownloads(PROFILE);
    return fake;
}

describe('a place the server never got', () => {
    afterEach(() => {
        closeDownloads();
        vi.useRealTimers();
        vi.unstubAllGlobals();
        localStorage.clear();
        delete window.voraDesktop;
    });

    it.each([
        [{ positionSeconds: 400 }, 'Place'],
        [{ positionSeconds: 1000, isPlayed: true }, 'Finished'],
        [{ positionSeconds: 0, isPlayed: false }, 'Unfinished'],
    ])('is kept for a podcast episode: %o', async (body, action) => {
        const fake = await openWith(savedDownload(bookInfo({ id: OTHER, type: 'Podcast' })));
        vi.stubGlobal('fetch', vi.fn().mockRejectedValue(new TypeError('no connection')));

        sendWhileLeaving('POST', `/podcasts/episodes/${OTHER}/state`, body);

        await vi.waitFor(() => expect(fake.read(null, 'progress.json')).toMatchObject([{ id: OTHER, kind: 'PodcastEpisode', action, positionSeconds: body.positionSeconds }]));
    });

    it('counts from when it was sent, so one that hangs does not replace a later one', async () => {
        const state = { bookId: BOOK, positionSeconds: 100, progress: 0.1, isFinished: false, timesFinished: 0, lastListenedAt: '2027-01-01T09:00:00Z' };
        const fake = await openWith(savedDownload(bookInfo()), { 'state.json': state, 'details.json': { chapters: [] } });
        const failures: (() => void)[] = [];
        const save = (positionSeconds: number) => apiClient.post(`/books/${BOOK}/progress`, { positionSeconds, playbackSpeed: 1 }, {
            serverId: 'home',
            adapter: config => new Promise((_resolve, reject) => { failures.push(() => reject(new AxiosError('no connection', AxiosError.ERR_NETWORK, config))); }),
        }).catch(() => undefined);
        vi.useFakeTimers({ toFake: ['Date'], now: new Date('2027-01-01T10:00:00Z') });
        const early = save(200);
        await vi.waitFor(() => expect(failures).toHaveLength(1));
        vi.setSystemTime(new Date('2027-01-01T10:00:05Z'));
        const late = save(300);
        await vi.waitFor(() => expect(failures).toHaveLength(2));

        vi.setSystemTime(new Date('2027-01-01T10:00:06Z'));
        failures[1]();
        await late;
        await vi.waitFor(() => expect(fake.read(null, 'progress.json')).toHaveLength(1));
        vi.setSystemTime(new Date('2027-01-01T10:00:30Z'));
        failures[0]();
        await early;

        await vi.waitFor(() => expect(fake.read(null, 'progress.json')).toHaveLength(2));
        const kept = fake.read<{ positionSeconds: number; at: number }[]>(null, 'progress.json') ?? [];
        expect(kept.map(({ positionSeconds, at }) => [positionSeconds, new Date(at).getUTCSeconds()])).toEqual([[200, 0], [300, 5]]);
        expect(fake.read(`media-${BOOK}`, 'state.json')).toMatchObject({ positionSeconds: 300 });
    });
});
