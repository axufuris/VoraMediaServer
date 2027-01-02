import { AxiosError, AxiosHeaders } from 'axios';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import type { DownloadCheck, PreparedDownload } from '../api/Downloads/downloadService';
import { allowAccess, BOOK, bookInfo, fakeDownloads, OTHER, PROFILE, savedDownload, type FakeDownloads } from '../test/fakeDownloads';
import { blockDownloads, closeDownloads, getDownloads, openDownloads, removeFinished, setRemovesWhenFinished, startDownload, syncDownloads, USUAL_LIMIT_BYTES } from './downloadManager';

const mocks = vi.hoisted(() => ({ check: vi.fn(), prepare: vi.fn(), sendProgress: vi.fn(), getBook: vi.fn(), getState: vi.fn(), getBookmarks: vi.fn(), getEpisodes: vi.fn() }));
vi.mock('../api/Downloads/downloadService', () => ({ downloadService: mocks }));
vi.mock('../api/Podcasts/podcastService', () => ({ podcastService: mocks }));
vi.mock('../api/Books/bookService', () => ({ bookService: mocks }));
vi.mock('./savedProfiles', () => ({ rememberProfiles: () => Promise.resolve(), removeOtherAccounts: () => Promise.resolve() }));

const state = { bookId: BOOK, positionSeconds: 100, progress: 0.1, isFinished: false, timesFinished: 0 };
const answer = (change: Partial<DownloadCheck> = {}): DownloadCheck => ({ allowed: true, removeAll: false, deviceKey: 'one', validForSeconds: 3600, items: [], ...change });
const prepared = (change: Partial<PreparedDownload> = {}): PreparedDownload => ({
    kind: 'Media', id: BOOK, type: 'Audiobook', status: 'Ready', version: 'v2', totalBytes: 2000, isEstimate: false, retryAfterSeconds: null, progress: null, problem: null,
    files: [
        { role: 'Audio', name: 'Second.m4b', url: '/api/downloads/file/b', sizeBytes: 10, contentType: null, partIndex: 1, startSeconds: 600, durationSeconds: 400 },
        { role: 'Audio', name: 'First.mp3', url: '/api/downloads/file/a', sizeBytes: 10, contentType: null, partIndex: 0, startSeconds: 0, durationSeconds: 600 },
    ],
    ...change,
});

describe('the downloads of a profile', () => {
    let fake: FakeDownloads;

    beforeEach(() => {
        vi.clearAllMocks();
        fake = fakeDownloads();
        allowAccess(fake);
        mocks.check.mockResolvedValue(answer());
        mocks.getState.mockResolvedValue(state);
        mocks.getBookmarks.mockResolvedValue([]);
        mocks.getBook.mockResolvedValue({ id: BOOK, format: 'Audiobook', title: 'Night Train', authors: 'Mara Field', lengthSeconds: 1000, state });
        vi.stubGlobal('fetch', vi.fn(() => Promise.resolve(new Response('["/assets/app.mjs"]', { headers: { 'content-type': 'application/json' } }))));
        vi.spyOn(console, 'warn').mockImplementation(() => undefined);
    });

    afterEach(() => {
        closeDownloads();
        vi.unstubAllGlobals();
        vi.restoreAllMocks();
        vi.useRealTimers();
        delete window.voraDesktop;
    });

    it('saves a title with its parts in order, its place and the web app, and sets the usual space aside first', async () => {
        await openDownloads(PROFILE);
        await startDownload({ id: BOOK, type: 'Audiobook', title: 'Night Train' }, prepared());

        expect(fake.bridge.setLimit).toHaveBeenCalledWith(PROFILE, USUAL_LIMIT_BYTES);
        const [, key, info, files] = vi.mocked(fake.bridge.save).mock.calls[0];
        expect(files.map(({ name, url }) => [name, url])).toEqual([['part-1.mp3', '/api/downloads/file/a'], ['part-2.m4b', '/api/downloads/file/b']]);
        expect(JSON.parse(info)).toMatchObject({ version: 'v2', parts: [{ startSeconds: 0 }, { startSeconds: 600 }] });
        expect(fake.read(key, 'state.json')).toEqual(state);
        await vi.waitFor(() => expect(fake.bridge.saveApp).toHaveBeenCalledWith(['/assets/app.mjs']));
    });

    it('leaves a chosen limit alone', async () => {
        fake.texts.set(`${PROFILE}//settings.json`, '{"removesWhenFinished":false}');
        await openDownloads(PROFILE);
        await startDownload({ id: BOOK, type: 'Audiobook', title: 'Night Train' }, prepared());

        expect(fake.bridge.setLimit).not.toHaveBeenCalled();
    });

    it('waits for a file the server is still making, then saves it', async () => {
        vi.useFakeTimers();
        await openDownloads(PROFILE);
        await startDownload({ id: BOOK, type: 'Audiobook', title: 'Night Train' }, prepared({ status: 'Preparing', retryAfterSeconds: 5, progress: 20, files: [] }));
        expect(getDownloads().queue).toMatchObject([{ id: BOOK, progress: 20 }]);

        mocks.prepare.mockResolvedValue([prepared()]);
        await vi.advanceTimersByTimeAsync(5000);

        expect(fake.bridge.save).toHaveBeenCalledTimes(1);
        expect(getDownloads().queue).toEqual([]);
    });

    it('removes what the profile may no longer keep, and marks a newer file', async () => {
        fake.put(savedDownload(bookInfo()), { 'state.json': state });
        fake.put(savedDownload(bookInfo({ id: OTHER, title: 'Salt Road' })), { 'state.json': { ...state, bookId: OTHER } });
        mocks.check.mockResolvedValue(answer({ items: [{ kind: 'Media', id: BOOK, state: 'NotAllowed' }, { kind: 'Media', id: OTHER, state: 'Newer' }] }));
        await openDownloads(PROFILE);
        await syncDownloads();

        expect(getDownloads().titles.map(({ info }) => [info.id, info.serverState])).toEqual([[OTHER, 'Newer']]);
        expect(getDownloads().notice).toContain('1 download was removed');
    });

    it('removes everything when the profile may not download any more', async () => {
        fake.put(savedDownload(bookInfo()), { 'state.json': state });
        mocks.check.mockResolvedValue(answer({ allowed: false }));
        await openDownloads(PROFILE);
        await syncDownloads();

        expect(fake.records.size).toBe(0);
        expect(getDownloads().isAllowed).toBe(false);
    });

    it('removes everything when an admin asked for it, and keeps the new key', async () => {
        fake.put(savedDownload(bookInfo()), { 'state.json': state });
        fake.texts.set('//device.json', '{"deviceKey":"one"}');
        mocks.check.mockResolvedValue(answer({ removeAll: true, deviceKey: 'two' }));
        await openDownloads(PROFILE);
        await syncDownloads();

        expect(fake.bridge.removeAll).toHaveBeenCalledTimes(1);
        expect(mocks.check.mock.calls[0][1]).toBe('one');
        expect(fake.read(null, 'device.json', null)).toEqual({ deviceKey: 'two' });
    });

    it('locks on a blocked device, and changes nothing when the server does not answer', async () => {
        fake.put(savedDownload(bookInfo()), { 'state.json': state });
        await openDownloads(PROFILE);
        mocks.check.mockRejectedValueOnce(new AxiosError('no answer', AxiosError.ERR_NETWORK));
        await syncDownloads();
        expect(getDownloads()).toMatchObject({ isLocked: false, isAllowed: true });

        const config = { headers: new AxiosHeaders() };
        mocks.check.mockRejectedValueOnce(new AxiosError('blocked', undefined, config, undefined, { status: 403, statusText: '', data: null, headers: {}, config }));
        await syncDownloads();
        expect(getDownloads().isLocked).toBe(true);
        expect(fake.records.size).toBe(1);
    });

    it('keeps the allowed hours with the check, and does not take being outside them, or no profile being signed in, for a blocked device', async () => {
        fake.put(savedDownload(bookInfo()), { 'state.json': state });
        const openTimes = [{ from: '2027-01-04T14:00:00Z', until: '2027-01-05T02:00:00Z' }];
        mocks.check.mockResolvedValueOnce(answer({ openTimes }));
        await openDownloads(PROFILE);
        await syncDownloads();
        expect(fake.read(null, 'check.json')).toMatchObject({ openTimes });

        const config = { headers: new AxiosHeaders() };
        for (const code of ['outside_allowed_hours', 'profile_required']) {
            mocks.check.mockRejectedValueOnce(new AxiosError('closed', undefined, config, undefined, { status: 403, statusText: '', data: { code }, headers: {}, config }));
            await syncDownloads();
            expect(getDownloads().isLocked).toBe(false);
            expect(fake.records.size).toBe(1);
        }
    });

    it('locks every profile here when the sign-in is refused, and removes nothing', async () => {
        const second = '44444444-4444-4444-8444-444444444444';
        fake.put(savedDownload(bookInfo()), { 'state.json': state });
        fake.put(savedDownload(bookInfo({ id: OTHER }), { profileId: second }));
        await openDownloads(PROFILE);
        await blockDownloads();

        expect(getDownloads().isLocked).toBe(true);
        expect(fake.read(null, 'check.json', second)).toMatchObject({ blocked: true });
        expect(fake.records.size).toBe(2);

        await syncDownloads();
        expect(getDownloads().isLocked).toBe(false);
    });

    it('removes a finished title only when it was finished here and some minutes ago', async () => {
        const finished = { ...state, isFinished: true, timesFinished: 1 };
        fake.put(savedDownload(bookInfo()), { 'state.json': { ...finished, lastListenedAt: new Date().toISOString() } });
        fake.put(savedDownload(bookInfo({ id: OTHER, timesFinished: 1 })), { 'state.json': { ...finished, bookId: OTHER, lastListenedAt: '2026-01-01T00:00:00Z' } });
        await openDownloads(PROFILE);
        await setRemovesWhenFinished(true);
        expect(fake.records.size).toBe(2);

        vi.setSystemTime(Date.now() + 10 * 60_000);
        await removeFinished();
        expect([...fake.records.keys()]).toEqual([`media-${OTHER}`]);
    });

    it('saves a podcast episode with its show and place, and follows it while it plays', async () => {
        await openDownloads(PROFILE);
        const episode = { id: OTHER, type: 'Podcast' as const, title: 'Fog', line: 'Harbour Talk', group: { id: 'show', title: 'Harbour Talk' }, lengthSeconds: 1000, feedId: 'feed', positionSeconds: 100 };
        const file = { role: 'Audio' as const, name: 'audio.mp3', url: '/api/downloads/file/a', sizeBytes: null, contentType: 'audio/mpeg' };
        await startDownload(episode, prepared({ kind: 'PodcastEpisode', id: OTHER, files: [file] }));

        const key = `media-${OTHER}`;
        expect(JSON.parse(vi.mocked(fake.bridge.save).mock.calls[0][2])).toMatchObject({ type: 'Podcast', feedId: 'feed', group: { id: 'show' } });
        expect(fake.read(key, 'state.json')).toMatchObject({ episodeId: OTHER, positionSeconds: 100, progress: 0.1 });

        window.dispatchEvent(new CustomEvent('podcast:episode-state-changed', { detail: { episodeId: OTHER, positionSeconds: 500, isPlayed: false } }));
        await vi.waitFor(() => expect(fake.read(key, 'state.json')).toMatchObject({ positionSeconds: 500 }));

        mocks.getEpisodes.mockResolvedValue([{ id: OTHER, positionSeconds: 800, isPlayed: false }, { id: BOOK, positionSeconds: 5, isPlayed: false }]);
        await syncDownloads();
        expect(mocks.check.mock.calls[0][2]).toMatchObject([{ kind: 'PodcastEpisode', id: OTHER }]);
        expect(mocks.getEpisodes).toHaveBeenCalledWith('feed', 500, undefined);
        expect(fake.read(key, 'state.json')).toMatchObject({ positionSeconds: 800 });
    });
});
