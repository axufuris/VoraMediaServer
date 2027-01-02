import { beforeEach, describe, expect, it, vi } from 'vitest';
import type { PreparedDownload } from '../api/Downloads/downloadService';
import type { Episode, MediaItem } from '../api/Media/mediaService';
import { allowAccess, bookInfo, fakeDownloads, PROFILE, savedDownload, type FakeDownloads } from '../test/fakeDownloads';
import { episodeState, type DownloadInfo } from './downloadInfo';
import { closeDownloads, getDownloads, keepNextEpisodes, keepShow, openDownloads, removeByHand, removeEveryDownload, syncDownloads } from './downloadManager';

const SHOW = 'show';
const mocks = vi.hoisted(() => ({ check: vi.fn(), prepare: vi.fn(), getMediaItem: vi.fn(), getUpNext: vi.fn(), getMarkers: vi.fn(() => Promise.resolve([])) }));
vi.mock('../api/Downloads/downloadService', () => ({ downloadService: mocks }));
vi.mock('../api/Media/mediaService', () => ({ mediaService: mocks }));
vi.mock('../api/Users/profileService', () => ({ profileService: { getMyPlaybackPreferences: () => Promise.resolve({}) } }));
vi.mock('./savedProfiles', () => ({ rememberProfiles: () => Promise.resolve(), removeOtherAccounts: () => Promise.resolve() }));

const part = { id: 'part', filePath: '', fileSizeBytes: 10, durationSeconds: 1000 };
const episodes: Episode[] = [1, 2, 3, 4, 5].map(number => ({ id: `e${number}`, title: `Part ${number}`, seasonNumber: 1, episodeNumber: number, isPlayed: false }));
const ready = (id: string): PreparedDownload => ({
    kind: 'Media', id, type: 'Episode', status: 'Ready', version: '1', totalBytes: 10, isEstimate: false, retryAfterSeconds: null, progress: null, problem: null,
    files: [{ role: 'Video', name: 'video.mp4', url: '/v', sizeBytes: 10, contentType: null }],
});

describe('keeping the next episodes of a show', () => {
    let fake: FakeDownloads;
    const here = () => [...fake.records.keys()].map(key => key.replace('media-', '')).sort();
    const put = (change: Partial<DownloadInfo>, isWatched: boolean) => {
        const info = bookInfo({ type: 'Episode', coverName: null, parts: [], group: { id: SHOW, title: 'Lantern Row' }, ...change });
        fake.put(savedDownload(info), { 'state.json': episodeState(info.id, 0, isWatched, 1000, null, '2026-01-01T00:00:00Z') });
    };

    beforeEach(() => {
        closeDownloads();
        vi.clearAllMocks();
        vi.useRealTimers();
        vi.stubGlobal('fetch', vi.fn(() => Promise.resolve(new Response('', { status: 404 }))));
        for (const episode of episodes) episode.isPlayed = false;
        fake = fakeDownloads();
        allowAccess(fake);
        mocks.check.mockResolvedValue({ allowed: true, removeAll: false, deviceKey: 'one', validForSeconds: null, items: [] });
        mocks.prepare.mockImplementation((_profileId: string, items: { id: string }[]) => Promise.resolve(items.map(({ id }) => ready(id))));
        mocks.getUpNext.mockImplementation(() => Promise.resolve({ nextItem: episodes.find(({ isPlayed }) => !isPlayed), relatedLists: [] }));
        mocks.getMediaItem.mockImplementation((id: string) => Promise.resolve<Partial<MediaItem>>(
            id === SHOW ? { id, title: 'Lantern Row', type: 'TvShow', episodes } : { ...episodes.find(each => each.id === id), type: 'Episode', tvShowId: SHOW, tvShowTitle: 'Lantern Row', mediaParts: [part] }));
    });

    it('saves the next three in the chosen quality, and after one is watched saves another and removes it', async () => {
        await openDownloads(PROFILE);
        await keepShow({ id: SHOW, title: 'Lantern Row' }, 'P720');
        await keepNextEpisodes();
        expect(here()).toEqual(['e1', 'e2', 'e3']);
        expect(mocks.prepare.mock.calls[0][1]).toEqual(['e1', 'e2', 'e3'].map(id => ({ kind: 'Media', id, quality: 'P720' })));

        episodes[0].isPlayed = true;
        await syncDownloads();
        expect(here()).toEqual(['e1', 'e2', 'e3', 'e4']);

        vi.setSystemTime(Date.now() + 10 * 60_000);
        await syncDownloads();
        expect(here()).toEqual(['e2', 'e3', 'e4']);
    });

    it('leaves a watched episode that was downloaded by hand', async () => {
        episodes[0].isPlayed = true;
        put({ id: 'e1' }, true);
        await openDownloads(PROFILE);
        await keepShow({ id: SHOW, title: 'Lantern Row' }, 'Original');
        await keepNextEpisodes();
        expect(here()).toEqual(['e1', 'e2', 'e3', 'e4']);
    });

    it('does not bring back an episode that was removed by hand, and forgets the show with every download', async () => {
        await openDownloads(PROFILE);
        await keepShow({ id: SHOW, title: 'Lantern Row' }, 'Original');
        await keepNextEpisodes();
        await removeByHand(['e2']);
        await keepNextEpisodes();
        expect(here()).toEqual(['e1', 'e3', 'e4']);

        await removeEveryDownload();
        await keepNextEpisodes();
        expect(here()).toEqual([]);
        expect(getDownloads().keptShows).toEqual([]);
        expect(fake.read(null, 'kept-shows.json')).toEqual([]);
    });
});
