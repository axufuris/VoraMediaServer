import { afterEach, describe, expect, it, vi } from 'vitest';
import { sendWhileLeaving } from '../api/client';
import { bookInfo, fakeDownloads, OTHER, PROFILE, savedDownload } from '../test/fakeDownloads';
import { serverVault } from '../utils/serverVault';
import { closeDownloads, openDownloads } from './downloadManager';

vi.mock('../api/Downloads/downloadService', () => ({ downloadService: {} }));

describe('a place the server never got', () => {
    afterEach(() => {
        closeDownloads();
        vi.unstubAllGlobals();
        localStorage.clear();
        delete window.voraDesktop;
    });

    it.each([
        [{ positionSeconds: 400 }, 'Place'],
        [{ positionSeconds: 1000, isPlayed: true }, 'Finished'],
        [{ positionSeconds: 0, isPlayed: false }, 'Unfinished'],
    ])('is kept for a podcast episode: %o', async (body, action) => {
        const fake = fakeDownloads();
        fake.put(savedDownload(bookInfo({ id: OTHER, type: 'Podcast' })));
        serverVault.addOrUpdateServer({ id: 'home', name: 'Home', url: window.location.origin, token: 'tok', profileId: PROFILE, isAdmin: false });
        serverVault.setActiveServerId('home');
        await openDownloads(PROFILE);
        vi.stubGlobal('fetch', vi.fn().mockRejectedValue(new TypeError('no connection')));

        sendWhileLeaving('POST', `/podcasts/episodes/${OTHER}/state`, body);

        await vi.waitFor(() => expect(fake.read(null, 'progress.json')).toMatchObject([{ id: OTHER, kind: 'PodcastEpisode', action, positionSeconds: body.positionSeconds }]));
    });
});
