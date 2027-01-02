import { beforeEach, describe, expect, it, vi } from 'vitest';
import type { DownloadProgress } from '../api/Downloads/downloadService';
import { BOOK, fakeDownloads, OTHER, PROFILE, type FakeDownloads } from '../test/fakeDownloads';
import { changeNoted, noteProgress, sendProgressList } from './progressList';

const sendProgress = vi.hoisted(() => vi.fn<(entries: DownloadProgress[]) => Promise<{ key: string; state: string }[]>>());
vi.mock('../api/Downloads/downloadService', () => ({ downloadService: { sendProgress } }));

const list = (fake: FakeDownloads) => fake.read<{ id: string; action: string; progress?: number }[]>(null, 'progress.json') ?? [];

describe('what was read offline', () => {
    let fake: FakeDownloads;

    beforeEach(() => {
        vi.clearAllMocks();
        fake = fakeDownloads(true);
        sendProgress.mockImplementation((_profileId, entries) => Promise.resolve(entries.map(({ key }) => ({ key, state: 'Saved' }))));
    });

    it('keeps only the latest place of a title, and everything else in order', async () => {
        await noteProgress(PROFILE, { id: BOOK, action: 'Place', progress: 0.1 }, 'PC');
        await noteProgress(PROFILE, { id: OTHER, action: 'Place', progress: 0.5 }, 'PC');
        await noteProgress(PROFILE, { id: BOOK, action: 'Place', progress: 0.2 }, 'PC');
        await noteProgress(PROFILE, { id: BOOK, action: 'Finished' }, 'PC');
        await noteProgress(PROFILE, { id: BOOK, action: 'Place', progress: 0.3 }, 'PC');

        expect(list(fake).map(({ id, action, progress }) => [id, action, progress])).toEqual([
            [OTHER, 'Place', 0.5], [BOOK, 'Place', 0.2], [BOOK, 'Finished', undefined], [BOOK, 'Place', 0.3],
        ]);
    });

    it('keeps a later place when an earlier one is noted after it', async () => {
        const now = Date.now();
        await noteProgress(PROFILE, { id: BOOK, action: 'Place', progress: 0.1 }, 'PC', now - 40_000);
        await noteProgress(PROFILE, { id: BOOK, action: 'Place', progress: 0.3 }, 'PC', now);
        await noteProgress(PROFILE, { id: BOOK, action: 'Place', progress: 0.2 }, 'PC', now - 30_000);

        expect(list(fake).map(({ progress }) => progress)).toEqual([0.2, 0.3]);
    });

    it('sends the oldest first with how long ago each was, and forgets what was answered', async () => {
        await noteProgress(PROFILE, { id: BOOK, action: 'Finished' }, 'PC', Date.now() - 60_000);
        await noteProgress(PROFILE, { id: OTHER, action: 'Finished' }, 'PC', Date.now() - 3_600_000);

        await sendProgressList(PROFILE);

        expect(sendProgress).toHaveBeenCalledTimes(1);
        const [[, sent]] = sendProgress.mock.calls;
        expect(sent.map(({ id, secondsAgo }) => [id, secondsAgo])).toEqual([[OTHER, 3600], [BOOK, 60]]);
        expect(list(fake)).toEqual([]);
    });

    it('keeps everything when the server does not answer', async () => {
        sendProgress.mockRejectedValue(new Error('no answer'));
        await noteProgress(PROFILE, { id: BOOK, action: 'Finished' }, 'PC');

        await expect(sendProgressList(PROFILE)).rejects.toThrow();

        expect(list(fake)).toHaveLength(1);
    });

    it('takes back a bookmark that was never sent', async () => {
        const key = await noteProgress(PROFILE, { id: BOOK, action: 'Bookmark', positionSeconds: 4, note: 'a' }, 'PC');
        await changeNoted(PROFILE, key, { note: 'b' });
        expect(list(fake)[0]).toMatchObject({ note: 'b' });
        await changeNoted(PROFILE, key, null);
        expect(list(fake)).toEqual([]);
    });
});
