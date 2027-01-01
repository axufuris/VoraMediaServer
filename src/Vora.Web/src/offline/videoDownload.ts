import type { PreparedDownload, PreparedFile } from '../api/Downloads/downloadService';
import { mediaService, type AudioTrack, type MediaItem, type MediaPart, type SubtitleTrack } from '../api/Media/mediaService';
import { streamingService, type StreamDecisionPreview } from '../api/Streaming/streamingService';
import { knownLanguageName } from '../utils/trackLabels';
import { parseResolutionHeight } from '../utils/playbackDecision';
import { isSpecialsSeason, seasonEpisodeLabel } from '../utils/seasonLabel';
import { formatDate, yearOf } from '../utils/serverTime';
import { StorageKeys } from '../utils/storageKeys';
import { DETAILS_TEXT, episodeState, isEpisodeState, type DownloadedTitle, type DownloadInfo, type DownloadType, type EpisodeState, type TitleState, type TitleTexts } from './downloadInfo';
import type { DownloadTarget } from './downloadManager';

export const MARKERS_TEXT = 'markers.json';
export const CHOICE_TEXT = 'choice.json';

const SPECIALS_LAST = 9999;
const EPISODES_PER_SEASON = 1e9;
const COPIED_VIDEO = 'copied-video';
const COMMENTARY = /comment/i;

export type VideoChoice = Pick<StreamDecisionPreview, 'audioTrackId' | 'subtitleTrackId'>;

export const videoType = (media: Pick<MediaItem, 'type' | 'isHomeVideo'>): DownloadType | null =>
    media.isHomeVideo && media.type === 'Movie' ? 'HomeVideo' : media.type === 'Movie' || media.type === 'Episode' ? media.type : null;

export const episodePlace = (seasonNumber: number, episodeNumber: number): number =>
    (isSpecialsSeason(seasonNumber) ? SPECIALS_LAST : seasonNumber) * EPISODES_PER_SEASON + episodeNumber;

export const episodeName = ({ title, seasonNumber, episodeNumber, endEpisodeNumber }: Pick<MediaItem, 'title' | 'seasonNumber' | 'episodeNumber' | 'endEpisodeNumber'>): string =>
    seasonNumber != null && episodeNumber != null ? `${seasonEpisodeLabel(seasonNumber, episodeNumber, { endEpisodeNumber })} · ${title}` : title;

export const subtitleFile = (trackId: string): string => `subtitle-${trackId.replaceAll('-', '').toLowerCase()}.vtt`;

export const savesSubtitle = (file: PreparedFile): boolean => file.role === 'Subtitle' && /\.vtt$/i.test(file.name);

const trackIdIn = (name: string): string =>
    (/^subtitle-([0-9a-f]{32})\.vtt$/i.exec(name)?.[1] ?? '').replace(/^(.{8})(.{4})(.{4})(.{4})(.{12})$/, '$1-$2-$3-$4-$5').toLowerCase();

const savedSubtitles = (files: PreparedFile[]): SubtitleTrack[] => files.filter(savesSubtitle).map(file => ({
    id: trackIdIn(file.name), codec: 'webvtt', language: file.language ?? undefined, title: file.label ?? undefined,
    isForced: file.isForced, isHearingImpaired: file.isHearingImpaired, isExternal: true,
}));

function copiedAudio(tracks: AudioTrack[]): AudioTrack[] {
    const inOrder = [...tracks].sort((a, b) => Number(b.isDefault ?? false) - Number(a.isDefault ?? false) || (a.embeddedPosition ?? 0) - (b.embeddedPosition ?? 0));
    const main = inOrder.filter(track => !COMMENTARY.test(track.title ?? ''));
    const byLanguage = new Map<string, AudioTrack>();
    for (const track of main.length > 0 ? main : inOrder) {
        const language = (knownLanguageName(track.language) ?? track.language ?? '').trim().toLowerCase();
        if (!byLanguage.has(language)) byLanguage.set(language, track);
    }
    return [...byLanguage.values()].map((track, index) => ({ ...track, codec: 'aac', channels: 2, isDefault: index === 0, embeddedPosition: index }));
}

function sourceOfCopy(parts: MediaPart[], files: PreparedFile[], height: number): MediaPart | undefined {
    const subtitles = new Set(files.filter(savesSubtitle).map(file => trackIdIn(file.name)));
    const bySubtitle = parts.find(part => part.subtitleTracks?.some(track => subtitles.has(track.id.toLowerCase())));
    if (bySubtitle) return bySubtitle;
    const tall = parts.filter(part => parseResolutionHeight(part.resolution) >= height);
    const isHdr = (part: MediaPart) => Number(part.videoTracks?.some(track => track.hdrType && track.hdrType !== 'SDR') ?? false);
    return [...(tall.length > 0 ? tall : parts)].sort((a, b) => isHdr(a) - isHdr(b) || parseResolutionHeight(a.resolution) - parseResolutionHeight(b.resolution))[0];
}

const copiedFrom = (source: MediaPart | undefined, video: PreparedFile, files: PreparedFile[], quality: DownloadTarget['quality']): MediaPart => ({
    id: source?.id ?? '',
    edition: source?.edition,
    resolution: quality === 'P720' ? '720p' : '1080p',
    container: 'mp4',
    durationSeconds: video.durationSeconds ?? source?.durationSeconds,
    fileSizeBytes: video.sizeBytes ?? undefined,
    filePath: '',
    videoTracks: [{ id: COPIED_VIDEO, codec: 'h264', bitDepth: 8, isDefault: true }],
    audioTracks: copiedAudio(source?.audioTracks ?? []),
    subtitleTracks: savedSubtitles(files),
});

export function savedPart(parts: MediaPart[], files: PreparedFile[], quality: DownloadTarget['quality']): MediaPart | null {
    const video = files.find(file => file.role === 'Video');
    if (!video) return null;
    const same = parts.find(part => part.fileSizeBytes === video.sizeBytes);
    const isCopy = !same && quality !== undefined && quality !== 'Original';
    if (isCopy) return copiedFrom(sourceOfCopy(parts, files, quality === 'P720' ? 720 : 1080), video, files, quality);
    const part = same ?? parts[0];
    if (!part) return null;
    const saved = new Set(files.filter(savesSubtitle).map(file => file.name.toLowerCase()));
    return { ...part, subtitleTracks: part.subtitleTracks?.filter(track => !track.isExternal || saved.has(subtitleFile(track.id))) };
}

const watchedState = (media: Pick<MediaItem, 'id' | 'isPlayed' | 'resumePositionSeconds'>, lengthSeconds: number, before: TitleState | null): EpisodeState =>
    episodeState(media.id, media.resumePositionSeconds ?? 0, media.isPlayed ?? false, lengthSeconds, before && isEpisodeState(before) ? before : null);

function describeVideo(media: MediaItem, type: DownloadType, lengthSeconds: number): Omit<DownloadInfo, 'version' | 'serverState' | 'coverName' | 'packageName' | 'parts' | 'timesFinished'> {
    const shared = { id: media.id, type, coverUrl: media.posterUrl ?? null, lengthSeconds };
    if (type !== 'Episode') {
        const line = type === 'HomeVideo' ? formatDate(media.releaseDate) : String(yearOf(media.releaseDate) ?? '');
        return { ...shared, title: media.title, line, group: null };
    }
    return {
        ...shared,
        title: episodeName(media),
        line: media.tvShowTitle ?? '',
        group: media.tvShowId ? { id: media.tvShowId, title: media.tvShowTitle ?? '' } : null,
        place: episodePlace(media.seasonNumber ?? 0, media.episodeNumber ?? 0),
        seasonId: media.seasonId,
    };
}

async function choiceFor(id: string, part: MediaPart, serverId?: string): Promise<VideoChoice | null> {
    const deviceId = localStorage.getItem(StorageKeys.deviceId);
    if (!deviceId || !part.id) return null;
    try {
        const { audioTrackId, subtitleTrackId } = await streamingService.previewDecision(id, deviceId, { serverId, mediaPartId: part.id });
        return { audioTrackId, subtitleTrackId };
    } catch {
        return null;
    }
}

export async function readVideoTexts(target: DownloadTarget, prepared: PreparedDownload, before: TitleState | null, serverId?: string): Promise<TitleTexts> {
    const [media, markers] = await Promise.all([
        mediaService.getMediaItem(target.id, serverId),
        mediaService.getMarkers(target.id, serverId).catch(() => []),
    ]);
    const part = savedPart(media.mediaParts ?? [], prepared.files, target.quality);
    const choice = part && await choiceFor(target.id, part, serverId);
    const lengthSeconds = part?.durationSeconds ?? (media.durationMinutes ?? 0) * 60;
    const state = watchedState(media, lengthSeconds, before);
    return {
        description: { ...describeVideo(media, target.type, lengthSeconds), timesFinished: state.timesFinished },
        state,
        texts: [[DETAILS_TEXT, { ...media, mediaParts: part ? [part] : [] }], [MARKERS_TEXT, markers], ...(choice ? [[CHOICE_TEXT, choice] satisfies [string, object]] : [])],
    };
}

export const describeRecording = (target: DownloadTarget): TitleTexts => ({
    description: {
        id: target.id, type: 'Recording', title: target.title, line: target.line ?? '', group: target.group ?? null, place: target.place ?? null,
        coverUrl: null, lengthSeconds: target.lengthSeconds ?? 0, timesFinished: 0, commercials: target.commercials,
    },
    state: null,
    texts: [],
});

export async function watchedStates(titles: DownloadedTitle[], serverId?: string): Promise<[id: string, state: TitleState][]> {
    const byPage = new Map<string, DownloadedTitle[]>();
    for (const title of titles) {
        const page = title.info.seasonId ?? title.info.id;
        byPage.set(page, [...byPage.get(page) ?? [], title]);
    }
    const found: [string, TitleState][] = [];
    for (const [page, each] of byPage) {
        try {
            const media = await mediaService.getMediaItem(page, serverId);
            for (const { info, state } of each) {
                const watched = info.id === media.id ? media : media.episodes?.find(episode => episode.id === info.id);
                if (watched) found.push([info.id, watchedState(watched, info.lengthSeconds, state)]);
            }
        } catch (error) {
            console.warn('Failed to ask what was watched', error);
        }
    }
    return found;
}
