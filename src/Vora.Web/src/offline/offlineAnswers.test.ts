import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import type { Bookmark, BookDetails, BookStream } from '../api/Books/bookService';
import type { ComicPages, ComicPanel } from '../api/Comics/comicService';
import { allowAccess, BOOK, bookInfo, fakeDownloads, OTHER, PROFILE, savedDownload, type FakeDownloads } from '../test/fakeDownloads';
import { closeDownloads } from './downloadManager';
import { takeLeftPlaces, writeLeftPlace } from './leftPlaces';
import { answerOffline, turnedAround } from './offlineAnswers';
import { chooseOfflineProfile } from './offlineMode';

const state = { bookId: BOOK, positionSeconds: 100, progress: 0.1, isFinished: false, timesFinished: 0 };
const details = { id: BOOK, format: 'Audiobook', title: 'Night Train', lengthSeconds: 1000, coverUrl: 'https://server/cover', chapters: [{ index: 0, title: 'One', startSeconds: 0, endSeconds: 1000 }], otherEditions: [{ id: OTHER }], state };
const list = (fake: FakeDownloads) => fake.read<{ action: string }[]>(null, 'progress.json') ?? [];

describe('answering without the server', () => {
    let fake: FakeDownloads;

    beforeEach(() => {
        fake = fakeDownloads(true);
        allowAccess(fake);
        fake.put(savedDownload(bookInfo()), { 'state.json': state, 'details.json': details });
        chooseOfflineProfile(PROFILE);
    });

    afterEach(() => {
        closeDownloads();
        chooseOfflineProfile(null);
        vi.unstubAllGlobals();
        delete window.voraDesktop;
    });

    it('opens a saved book with its own cover and no other editions', async () => {
        const book = await answerOffline({ method: 'GET', path: `/books/${BOOK}` }) as BookDetails;

        expect(book.coverUrl).toBe(`/vora-saved/${PROFILE}/media-${BOOK}/cover`);
        expect(book.otherEditions).toEqual([]);
    });

    it('plays every file of an audiobook', async () => {
        const stream = await answerOffline({ method: 'GET', path: `/books/${BOOK}/stream-url` }) as BookStream;

        expect(stream.parts?.map(part => [part.url.split('/').at(-1), part.startSeconds])).toEqual([['part-1.mp3', 0], ['part-2.mp3', 600]]);
    });

    it('saves a place here and lists it for the server', async () => {
        await answerOffline({ method: 'POST', path: `/books/${BOOK}/progress`, body: { positionSeconds: 500, playbackSpeed: 1 } });

        expect(fake.read(`media-${BOOK}`, 'state.json')).toMatchObject({ positionSeconds: 500, progress: 0.5 });
        expect(list(fake)).toMatchObject([{ action: 'Place', positionSeconds: 500 }]);
    });

    it('keeps the place that finished a book when it is read again, so the finish still reaches the server', async () => {
        const listenTo = (positionSeconds: number) => answerOffline({ method: 'POST', path: `/books/${BOOK}/progress`, body: { positionSeconds, playbackSpeed: 1 } });
        for (const place of [500, 980, 990, 100, 200]) await listenTo(place);

        expect(list(fake)).toMatchObject([{ positionSeconds: 980 }, { positionSeconds: 100 }, { positionSeconds: 200 }]);
        expect(fake.read(`media-${BOOK}`, 'state.json')).toMatchObject({ isFinished: false, timesFinished: 1, positionSeconds: 200 });
    });

    it('sends a start over of a finished book as unfinished and then its first place', async () => {
        await answerOffline({ method: 'POST', path: `/books/${BOOK}/finished` });
        await answerOffline({ method: 'POST', path: `/books/${BOOK}/start-over` });

        expect(list(fake)).toMatchObject([{ action: 'Finished' }, { action: 'Unfinished' }, { action: 'Place', positionSeconds: 0 }]);
        expect(fake.read(`media-${BOOK}`, 'state.json')).toMatchObject({ isFinished: false, positionSeconds: 0, progress: 0 });
    });

    it('adds a bookmark that can be taken back until it is sent', async () => {
        const mark = await answerOffline({ method: 'POST', path: `/books/${BOOK}/bookmarks`, body: { positionSeconds: 30, note: 'here' } }) as Bookmark;
        expect(mark).toMatchObject({ chapterTitle: 'One', note: 'here' });
        expect(list(fake)).toHaveLength(1);

        await answerOffline({ method: 'DELETE', path: `/books/${BOOK}/bookmarks/${mark.id}` });
        expect(await answerOffline({ method: 'GET', path: `/books/${BOOK}/bookmarks` })).toEqual([]);
        expect(list(fake)).toEqual([]);
    });

    it('picks up the place a book was left at when the window closed', async () => {
        writeLeftPlace(PROFILE, `/books/${BOOK}/progress`, { positionSeconds: 700, playbackSpeed: 1, secondsAgo: 30 });

        expect(await answerOffline({ method: 'GET', path: `/books/${BOOK}` })).toMatchObject({ positionSeconds: 700 });
        expect(list(fake)).toMatchObject([{ action: 'Place', positionSeconds: 700 }]);
        expect(takeLeftPlaces(PROFILE)).toEqual([]);
    });

    it('answers nothing for a title that is not here, for anything else, and once locked', async () => {
        await expect(answerOffline({ method: 'GET', path: `/books/${OTHER}` })).rejects.toThrow();
        await expect(answerOffline({ method: 'GET', path: '/libraries' })).rejects.toThrow();
        await expect(answerOffline({ method: 'DELETE', path: `/books/${BOOK}/bookmarks/from-the-server` })).rejects.toThrow();

        closeDownloads();
        fake.texts.set(`${PROFILE}//check.json`, JSON.stringify({ checkedAt: 1, validForSeconds: 60, allowed: true, blocked: false }));
        await expect(answerOffline({ method: 'GET', path: `/books/${BOOK}` })).rejects.toThrow();
    });

    it('reads a comic from its package', async () => {
        const comic = bookInfo({ id: OTHER, type: 'Comic', packageName: 'package.zip', parts: [] });
        fake.put(savedDownload(comic), {
            'state.json': { issueId: OTHER, pageIndex: 1, progress: 0.5, isFinished: false, timesFinished: 0 },
            'details.json': { id: OTHER, title: 'Tide #1', pageCount: 3, direction: 'LeftToRight' },
        });
        const fetched = vi.fn<(address: string) => Promise<Response>>(() => Promise.resolve(Response.json({ pages: [{ index: 0, smallUrl: '', mediumUrl: '', largeUrl: 'pages/0000.jpg' }] })));
        vi.stubGlobal('fetch', fetched);

        const pages = await answerOffline({ method: 'GET', path: `/comics/issues/${OTHER}/pages` }) as ComicPages;

        expect(fetched).toHaveBeenCalledWith(`/vora-saved/${PROFILE}/media-${OTHER}/package.zip/pages.json`);
        expect(pages.startPage).toBe(1);
        expect(pages.pages[0].largeUrl).toBe(`/vora-saved/${PROFILE}/media-${OTHER}/package.zip/pages/0000.jpg`);
    });

    it('turns panels around for reading from the right, row by row', () => {
        const panel = (left: number, top: number): ComicPanel => ({ left, top, width: 0.4, height: 0.4 });

        expect(turnedAround([panel(0, 0), panel(0.5, 0.02), panel(0, 0.5), panel(0.5, 0.5)]).map(({ left, top }) => [left, top])).toEqual([[0.5, 0.02], [0, 0], [0.5, 0.5], [0, 0.5]]);
    });

    it('plays a saved song and lists the play for the server', async () => {
        fake.put(savedDownload(bookInfo({ id: OTHER, type: 'Track', parts: [{ name: 'part-1.flac', startSeconds: 0, durationSeconds: 200 }] })));

        expect(await answerOffline({ method: 'POST', path: `/music/tracks/${OTHER}/play?quality=low` })).toMatchObject({ url: `/vora-saved/${PROFILE}/media-${OTHER}/part-1.flac` });
        await answerOffline({ method: 'POST', path: `/music/tracks/${OTHER}/played`, body: { durationListenedSeconds: 190, completed: true } });
        expect(list(fake)).toMatchObject([{ id: OTHER, action: 'Played', playedSeconds: 190, completed: true }]);
    });

    it('keeps the place in a podcast episode and finishes it', async () => {
        const state = { episodeId: OTHER, positionSeconds: 10, progress: 0.01, isFinished: false, timesFinished: 0 };
        fake.put(savedDownload(bookInfo({ id: OTHER, type: 'Podcast', parts: [{ name: 'part-1.mp3', startSeconds: 0, durationSeconds: 1000 }] })), { 'state.json': state });

        expect(await answerOffline({ method: 'GET', path: `/podcasts/episodes/${OTHER}/audio` })).toEqual({ url: `/vora-saved/${PROFILE}/media-${OTHER}/part-1.mp3` });
        await answerOffline({ method: 'POST', path: `/podcasts/episodes/${OTHER}/state`, body: { positionSeconds: 400 } });
        expect(list(fake)).toMatchObject([{ kind: 'PodcastEpisode', action: 'Place', positionSeconds: 400 }]);
        await answerOffline({ method: 'POST', path: `/podcasts/episodes/${OTHER}/state`, body: { positionSeconds: 1000, isPlayed: true } });
        expect(list(fake).at(-1)).toMatchObject({ kind: 'PodcastEpisode', action: 'Finished' });
        expect(fake.read(`media-${OTHER}`, 'state.json')).toMatchObject({ isFinished: true, timesFinished: 1 });
    });
});
