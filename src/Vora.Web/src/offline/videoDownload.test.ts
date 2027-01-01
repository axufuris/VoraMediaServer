import { beforeEach, describe, expect, it, vi } from 'vitest';
import type { PreparedDownload, PreparedFile } from '../api/Downloads/downloadService';
import type { MediaPart } from '../api/Media/mediaService';
import { episodePlace, readVideoTexts, savedPart, watchedStates } from './videoDownload';
import { bookInfo, savedDownload } from '../test/fakeDownloads';

const mocks = vi.hoisted(() => ({ getMediaItem: vi.fn(), getMarkers: vi.fn() }));
vi.mock('../api/Media/mediaService', () => ({ mediaService: mocks }));

const A = 'aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa';
const B = 'bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb';
const file = (change: Partial<PreparedFile>): PreparedFile => ({ role: 'Video', name: 'video.mkv', url: '/f', sizeBytes: 500, contentType: null, ...change });
const subtitle = (id: string): PreparedFile => file({ role: 'Subtitle', name: `subtitle-${id.replaceAll('-', '')}.vtt`, sizeBytes: null, language: 'eng', label: 'English' });
const part = (change: Partial<MediaPart>): MediaPart => ({ id: 'part', filePath: '', container: 'mkv', videoTracks: [], audioTracks: [], subtitleTracks: [], ...change });

describe('saving a video', () => {
    beforeEach(() => { vi.clearAllMocks(); localStorage.clear(); });

    it('keeps the version whose size is the saved file, without subtitles that were not saved', () => {
        const parts = [part({ id: 'small', fileSizeBytes: 100 }), part({ id: 'large', fileSizeBytes: 500, subtitleTracks: [{ id: A, isExternal: true }, { id: B, isExternal: true }, { id: 'inside', isExternal: false }] })];
        const kept = savedPart(parts, [file({}), subtitle(A)], 'Original');
        expect(kept?.id).toBe('large');
        expect(kept?.subtitleTracks?.map(({ id }) => id)).toEqual([A, 'inside']);
    });

    it('describes a smaller copy as it was made', () => {
        const source = part({
            fileSizeBytes: 9000, resolution: '2160p', subtitleTracks: [{ id: A, isExternal: false }],
            audioTracks: [{ id: 'en', language: 'eng', embeddedPosition: 0 }, { id: 'talk', language: 'eng', title: 'Commentary', embeddedPosition: 1 }, { id: 'fr', language: 'fre', isDefault: true, embeddedPosition: 2 }, { id: 'en2', language: 'eng', embeddedPosition: 3 }],
        });
        const kept = savedPart([source], [file({ name: 'video.mp4' }), subtitle(A)], 'P720');
        expect(kept).toMatchObject({ container: 'mp4', resolution: '720p', subtitleTracks: [{ id: A, isExternal: true, language: 'eng' }] });
        expect(kept?.audioTracks?.map(({ id, embeddedPosition }) => [id, embeddedPosition])).toEqual([['fr', 0], ['en', 1]]);
    });

    it('describes an episode by its show and number', async () => {
        mocks.getMediaItem.mockResolvedValue({ id: A, type: 'Episode', title: 'Landfall', tvShowId: B, tvShowTitle: 'Harbour', seasonId: 's', seasonNumber: 2, episodeNumber: 4, resumePositionSeconds: 100, mediaParts: [part({ fileSizeBytes: 500, durationSeconds: 1000 })] });
        mocks.getMarkers.mockResolvedValue([]);
        const prepared: PreparedDownload = { kind: 'Media', id: A, type: 'Episode', status: 'Ready', version: 'v', totalBytes: 500, isEstimate: false, retryAfterSeconds: null, progress: null, problem: null, files: [file({})] };
        const { description, state } = await readVideoTexts({ id: A, type: 'Episode', title: '' }, prepared, null);
        expect(description).toMatchObject({ title: 'S2 E4 · Landfall', line: 'Harbour', group: { id: B, title: 'Harbour' }, place: episodePlace(2, 4), seasonId: 's', lengthSeconds: 1000 });
        expect(state).toMatchObject({ positionSeconds: 100, progress: 0.1 });
    });

    it('puts specials after every season', () => {
        expect(episodePlace(0, 1)).toBeGreaterThan(episodePlace(40, 20260101));
    });

    it('asks once for the episodes of one season', async () => {
        const episode = (id: string) => { const info = bookInfo({ id, type: 'Episode', seasonId: 's' }); return { info, download: savedDownload(info), state: null }; };
        mocks.getMediaItem.mockResolvedValue({ id: 's', episodes: [{ id: A, isPlayed: true }, { id: B, resumePositionSeconds: 200 }] });
        const states = await watchedStates([episode(A), episode(B)]);
        expect(mocks.getMediaItem).toHaveBeenCalledTimes(1);
        expect(states.map(([id, state]) => [id, state.isFinished, state.progress])).toEqual([[A, true, 1], [B, false, 0.2]]);
    });
});
