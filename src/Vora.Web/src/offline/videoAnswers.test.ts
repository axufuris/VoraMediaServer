import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import type { MediaItem, UpNextResultVM } from '../api/Media/mediaService';
import type { StartSessionResponse } from '../api/Streaming/streamingService';
import { allowAccess, BOOK, bookInfo, fakeDownloads, OTHER, PROFILE, savedDownload, type FakeDownloads } from '../test/fakeDownloads';
import { closeDownloads } from './downloadManager';
import { answerOffline } from './offlineAnswers';
import { chooseOfflineProfile } from './offlineMode';
import { episodePlace } from './videoDownload';

const TRACK = '44444444-4444-4444-8444-444444444444';
const show = { id: 'show', title: 'Harbour' };
const noState = { positionSeconds: 0, progress: 0, isFinished: false, timesFinished: 0 };
const list = (fake: FakeDownloads) => fake.read<{ action: string; positionSeconds?: number; playedSeconds?: number; completed?: boolean }[]>(null, 'progress.json') ?? [];
const ask = <T,>(method: string, path: string, body?: object) => answerOffline({ method, path, body }) as Promise<T>;

describe('watching without the server', () => {
    let fake: FakeDownloads;

    const save = (id: string, episodeNumber: number) => fake.put(
        savedDownload(bookInfo({
            id, type: 'Episode', title: `S1 E${episodeNumber}`, group: show, place: episodePlace(1, episodeNumber), lengthSeconds: 1000, backdropName: 'backdrop',
            parts: [{ name: 'video.mkv', startSeconds: 0, durationSeconds: 1000 }],
        })),
        {
            'state.json': { episodeId: id, ...noState },
            'markers.json': [{ type: 'Intro' }],
            'choice.json': { audioTrackId: 'second', subtitleTrackId: TRACK },
            'details.json': {
                id, title: `Part ${episodeNumber}`, type: 'Episode', tvShowTitle: 'Harbour', seasonNumber: 1, episodeNumber,
                mediaParts: [{ id: 'part', container: 'mkv', videoTracks: [{ id: 'video', codec: 'hevc' }], audioTracks: [{ id: 'first', isDefault: true, embeddedPosition: 0 }, { id: 'second', codec: 'aac', embeddedPosition: 1 }], subtitleTracks: [{ id: TRACK, isExternal: true }] }],
            },
        },
    );

    beforeEach(() => {
        vi.useFakeTimers({ toFake: ['Date'] });
        fake = fakeDownloads(true);
        allowAccess(fake);
        save(BOOK, 1);
        save(OTHER, 2);
        chooseOfflineProfile(PROFILE);
    });

    afterEach(() => {
        closeDownloads();
        chooseOfflineProfile(null);
        vi.useRealTimers();
        vi.unstubAllGlobals();
        delete window.voraDesktop;
    });

    const start = () => ask<StartSessionResponse & { textSubtitleTrackId: string | null }>('POST', '/streaming/start', { mediaId: BOOK, startPosition: 0 });

    it('opens a saved episode with its own pictures, markers and the next one saved', async () => {
        const media = await ask<MediaItem>('GET', `/media/${BOOK}`);
        expect(media).toMatchObject({ title: 'Part 1', isPlayed: false, posterUrl: `/vora-saved/${PROFILE}/media-${BOOK}/cover`, backgroundUrl: `/vora-saved/${PROFILE}/media-${BOOK}/backdrop` });
        expect(await ask('GET', `/media/${BOOK}/markers`)).toEqual([{ type: 'Intro' }]);

        const next = await ask<UpNextResultVM>('GET', `/media/${BOOK}/up-next`);
        expect(next).toMatchObject({ nextItem: { id: OTHER, title: 'Part 2' }, relatedLists: [] });
        expect(next.previousItem).toBeUndefined();
    });

    it('plays the saved file with the tracks the server had picked', async () => {
        expect(await start()).toMatchObject({
            strategy: 'DirectPlay', streamUrl: `/vora-saved/${PROFILE}/media-${BOOK}/video.mkv`, audioTrackId: 'second', audioTrackPosition: 1, subtitleTrackId: null, textSubtitleTrackId: TRACK,
        });
    });

    it('keeps the place, and lists one play for the whole sitting', async () => {
        const { sessionId } = await start();
        const ping = async (currentPosition: number) => {
            vi.advanceTimersByTime(10_000);
            await ask('PUT', `/streaming/sessions/${sessionId}/ping`, { currentPosition, duration: 1000, isPaused: false });
        };
        await ping(10);
        await ping(400);
        expect(fake.read(`media-${BOOK}`, 'state.json')).toMatchObject({ positionSeconds: 400, progress: 0.4 });
        await ping(950);
        await ask('DELETE', `/streaming/sessions/${sessionId}`);

        expect(fake.read(`media-${BOOK}`, 'state.json')).toMatchObject({ isFinished: true, positionSeconds: 0 });
        const played = list(fake).filter(({ action }) => action === 'Played');
        expect(played).toMatchObject([{ playedSeconds: 30, completed: true, positionSeconds: 950 }]);
        expect(list(fake).filter(({ action }) => action === 'Place').at(-1)).toMatchObject({ positionSeconds: 950 });
        expect(list(fake).length).toBeLessThan(4);
    });

    it('marks an episode watched and unwatched', async () => {
        await ask('POST', `/media/${BOOK}/played?isPlayed=true`);
        expect(fake.read(`media-${BOOK}`, 'state.json')).toMatchObject({ isFinished: true });
        await ask('POST', `/media/${BOOK}/played?isPlayed=false`);
        expect(fake.read(`media-${BOOK}`, 'state.json')).toMatchObject({ isFinished: false });
        expect(list(fake).map(({ action }) => action)).toEqual(['Finished', 'Unfinished']);
    });

    it('reads a saved subtitle, and remembers another choice', async () => {
        const fetched = vi.fn<(address: string) => Promise<Response>>(() => Promise.resolve(new Response('WEBVTT')));
        vi.stubGlobal('fetch', fetched);
        const { sessionId } = await start();
        expect(await ask('GET', `/streaming/sessions/${sessionId}/subtitle/${TRACK}.vtt`)).toBe('WEBVTT');
        expect(fetched).toHaveBeenCalledWith(`/vora-saved/${PROFILE}/media-${BOOK}/subtitle-${TRACK.replaceAll('-', '')}.vtt`);

        await ask('PUT', `/streaming/choices/${BOOK}`, { subtitlesOff: true });
        expect(await start()).toMatchObject({ audioTrackId: 'second', textSubtitleTrackId: null });
    });

    it('plays a saved recording', async () => {
        fake.put(savedDownload(bookInfo({ id: TRACK, type: 'Recording', parts: [{ name: 'video.mp4', startSeconds: 0, durationSeconds: 0 }] })));
        closeDownloads();
        expect(await ask('POST', `/streaming/dvr/play/${TRACK}`)).toEqual({ url: `/vora-saved/${PROFILE}/media-${TRACK}/video.mp4` });
    });
});
