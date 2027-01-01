import { deviceName } from '../api/client';
import type { AudioTrack, MediaItem, MediaPart, SubtitleTrack, UpNextItemVM, UpNextResultVM } from '../api/Media/mediaService';
import type { RememberChoiceChange, StartSessionResponse } from '../api/Streaming/streamingService';
import { newId } from '../utils/deviceId';
import { pickChipAudioTrack } from '../utils/heroQualityChips';
import { fileOf, markFinished, markUnfinished, note, notHere, nowStamp, soundOf, type Answer, type AskedTitle, type OfflineRequest } from './answering';
import { DETAILS_TEXT, isEpisodeState, PREFERENCES_TEXT, type DownloadedTitle, type EpisodeState } from './downloadInfo';
import { findDownload, getDownloads } from './downloadManager';
import { readSaved, writeSaved } from './offlineMode';
import { changeNoted, noteProgress } from './progressList';
import { afterVideoPlace } from './readingRules';
import { CHOICE_TEXT, episodePlace, MARKERS_TEXT, subtitleFile, type VideoChoice } from './videoDownload';

const PREFERENCES_PATH = '/users/profiles/me/playback-preferences';
const START_PATH = '/streaming/start';
const SESSION_PATH = /^\/streaming\/sessions\/offline-([0-9a-f-]{36})-([^/]+)(?:\/(.*))?$/i;
const RECORDING_PATH = /^\/streaming\/dvr\/play\/([0-9a-f-]{36})$/i;
const CHOICES_PATH = /^\/streaming\/choices\/([0-9a-f-]{36})$/i;
const SPECIALS_FROM = episodePlace(0, 0);

type StartedOffline = StartSessionResponse & { textSubtitleTrackId: string | null };

interface Sitting {
    noteKey: string | null;
    startedAt: number;
    heardAt: number;
    positionSeconds: number;
    playedSeconds: number;
    wasPaused: boolean;
}

const sittings = new Map<string, Sitting>();

const stateOf = ({ state }: DownloadedTitle): EpisodeState => (state && isEpisodeState(state) ? state : notHere());

const savedVideo = (id: string): DownloadedTitle => {
    const title = findDownload(id);
    return title?.download.state === 'saved' ? title : notHere();
};

const readDetails = async (profileId: string, title: DownloadedTitle): Promise<MediaItem> =>
    await readSaved<MediaItem>(profileId, title.download.key, DETAILS_TEXT) ?? notHere();

const pictures = (profileId: string, title: DownloadedTitle): Pick<MediaItem, 'posterUrl' | 'backgroundUrl' | 'logoUrl'> => {
    const { coverName, backdropName } = title.info;
    const address = (name?: string | null) => (name ? fileOf({ profileId, title }, name) : undefined);
    return { posterUrl: address(coverName), backgroundUrl: address(backdropName), logoUrl: undefined };
};

async function details({ profileId, title }: AskedTitle): Promise<MediaItem> {
    const { isFinished, positionSeconds } = stateOf(title);
    return {
        ...await readDetails(profileId, title),
        ...pictures(profileId, title),
        isPlayed: isFinished,
        resumePositionSeconds: positionSeconds,
        extras: [], videos: [], trailerPick: null,
        cast: undefined,
    };
}

async function upNextItem(profileId: string, title: DownloadedTitle | undefined): Promise<UpNextItemVM | undefined> {
    if (!title) return undefined;
    const { id, title: name, tvShowTitle, seasonNumber, episodeNumber, endEpisodeNumber, type, overview } = await readDetails(profileId, title);
    return { id, title: name, tvShowTitle, seasonNumber, episodeNumber, endEpisodeNumber, type, overview, ...pictures(profileId, title) };
}

async function upNext({ profileId, title }: AskedTitle): Promise<UpNextResultVM> {
    const { group, place } = title.info;
    if (!group || place == null) return { relatedLists: [] };
    const isSpecial = place >= SPECIALS_FROM;
    const beside = getDownloads().titles
        .filter(({ info, download }) => info.type === 'Episode' && download.state === 'saved' && info.group?.id === group.id && info.place != null && info.place >= SPECIALS_FROM === isSpecial)
        .sort((a, b) => (a.info.place ?? 0) - (b.info.place ?? 0));
    const at = beside.findIndex(({ info }) => info.id === title.info.id);
    return { nextItem: await upNextItem(profileId, beside[at + 1]), previousItem: await upNextItem(profileId, beside[at - 1]), relatedLists: [] };
}

export async function answerVideo(asked: AskedTitle): Promise<Answer> {
    const { request, rest, profileId, title } = asked;
    switch (`${request.method} ${rest}`) {
        case 'GET ': return details(asked);
        case 'GET markers': return await readSaved<object[]>(profileId, title.download.key, MARKERS_TEXT) ?? [];
        case 'GET up-next': return upNext(asked);
        case 'POST played': return /[?&]isPlayed=true\b/i.test(request.path) ? markFinished(asked) : markUnfinished(asked);
        default: return notHere();
    }
}

const audioFor = (part: MediaPart | undefined, wanted: string | null | undefined): AudioTrack | undefined => pickChipAudioTrack(part?.audioTracks, wanted);

function subtitleFor(part: MediaPart | undefined, asked: string | undefined, choice: VideoChoice | null): SubtitleTrack | undefined {
    const find = (id?: string | null) => part?.subtitleTracks?.find(track => track.id === id);
    if (asked) return find(asked);
    return choice ? find(choice.subtitleTrackId) : part?.subtitleTracks?.find(track => track.isForced);
}

async function start(profileId: string, body: { mediaId: string; startPosition?: number; audioTrackId?: string; subtitleTrackId?: string }): Promise<StartedOffline> {
    const title = savedVideo(body.mediaId);
    const [part] = (await readDetails(profileId, title)).mediaParts ?? [];
    const choice = await readSaved<VideoChoice>(profileId, title.download.key, CHOICE_TEXT);
    const audio = audioFor(part, body.audioTrackId ?? choice?.audioTrackId);
    const subtitle = subtitleFor(part, body.subtitleTrackId, choice);
    const sessionId = `offline-${title.info.id}-${newId()}`;
    const now = Date.now();
    sittings.set(sessionId.toLowerCase(), { noteKey: null, startedAt: now, heardAt: now, positionSeconds: body.startPosition ?? 0, playedSeconds: 0, wasPaused: false });
    return {
        sessionId,
        streamUrl: soundOf({ profileId, title, request: { method: 'GET', path: START_PATH }, rest: '' }),
        videoTrackId: part?.videoTracks?.[0]?.id ?? '',
        audioTrackId: audio?.id ?? '',
        audioTrackPosition: audio?.embeddedPosition,
        subtitleTrackId: subtitle && !subtitle.isExternal ? subtitle.id : null,
        subtitleTrackPosition: subtitle && !subtitle.isExternal ? subtitle.embeddedPosition : null,
        textSubtitleTrackId: subtitle?.isExternal ? subtitle.id : null,
        strategy: 'DirectPlay',
        videoStrategy: 'DirectPlay',
        audioStrategy: 'DirectPlay',
        subtitleStrategy: null,
        videoCodec: part?.videoTracks?.[0]?.codec ?? '',
        audioCodec: audio?.codec ?? '',
        targetAudioChannels: audio?.channels ?? 2,
        container: part?.container ?? 'mp4',
        bandwidthKbps: part?.bitrateKbps ?? 0,
    };
}

async function ping(profileId: string, sessionId: string, title: DownloadedTitle, body: { currentPosition: number; duration: number; isPaused: boolean }): Promise<Answer> {
    const sitting = sittings.get(sessionId);
    const { currentPosition, duration, isPaused } = body;
    if (!sitting || (duration <= 0 && currentPosition <= 0)) return null;
    const now = Date.now();
    const passed = (now - sitting.heardAt) / 1000;
    const moved = currentPosition - sitting.positionSeconds;
    const played = sitting.playedSeconds + (isPaused && sitting.wasPaused ? 0 : Math.max(0, Math.min(passed, moved < 0 ? passed : moved)));
    const isStill = moved === 0;
    Object.assign(sitting, { heardAt: now, positionSeconds: currentPosition, playedSeconds: played, wasPaused: isPaused });
    if (isStill) return null;

    const asked: AskedTitle = { profileId, title, request: { method: 'PUT', path: '' }, rest: '' };
    const next = afterVideoPlace(stateOf(title), duration || title.info.lengthSeconds, currentPosition, nowStamp());
    await note(asked, { action: 'Place', positionSeconds: currentPosition }, next);
    if (played < 1) return null;
    const play = { playedSeconds: Math.round(played), completed: next.isFinished, positionSeconds: currentPosition };
    if (sitting.noteKey) await changeNoted(profileId, sitting.noteKey, { ...play, at: now });
    else sitting.noteKey = await noteProgress(profileId, { id: title.info.id, action: 'Played', startedAt: sitting.startedAt, ...play }, deviceName(), now);
    return null;
}

async function subtitleText(profileId: string, title: DownloadedTitle, trackId: string): Promise<string> {
    const answer = await fetch(fileOf({ profileId, title }, subtitleFile(trackId)));
    return answer.ok ? answer.text() : notHere();
}

async function answerSession(profileId: string, request: OfflineRequest, mediaId: string, sessionId: string, rest: string): Promise<Answer> {
    const title = savedVideo(mediaId);
    if (request.method === 'PUT' && rest === 'ping') return ping(profileId, sessionId, title, request.body as { currentPosition: number; duration: number; isPaused: boolean });
    if (request.method === 'DELETE' && !rest) {
        sittings.delete(sessionId);
        return null;
    }
    const subtitle = /^subtitle\/([0-9a-f-]{36})\.vtt$/i.exec(rest);
    return request.method === 'GET' && subtitle ? subtitleText(profileId, title, subtitle[1]) : notHere();
}

async function rememberChoice(profileId: string, mediaId: string, change: RememberChoiceChange): Promise<Answer> {
    const title = savedVideo(mediaId);
    const before = await readSaved<VideoChoice>(profileId, title.download.key, CHOICE_TEXT);
    await writeSaved<VideoChoice>(profileId, title.download.key, CHOICE_TEXT, {
        audioTrackId: change.audioTrackId ?? before?.audioTrackId ?? '',
        subtitleTrackId: change.subtitlesOff ? null : change.subtitleTrackId ?? before?.subtitleTrackId ?? null,
    });
    return { remembersVersion: false, remembersAudio: false, subtitle: 'Automatic' };
}

export async function answerVideoPlayer(profileId: string, request: OfflineRequest): Promise<Answer | undefined> {
    const [path] = request.path.split('?');
    if (path === PREFERENCES_PATH && request.method === 'GET') return await readSaved<object>(profileId, null, PREFERENCES_TEXT) ?? notHere();
    if (path === START_PATH) return start(profileId, request.body as { mediaId: string });
    const recording = RECORDING_PATH.exec(path);
    if (recording) return { url: soundOf({ profileId, title: savedVideo(recording[1]), request, rest: '' }) };
    const session = SESSION_PATH.exec(path);
    if (session) return answerSession(profileId, request, session[1], `offline-${session[1]}-${session[2]}`.toLowerCase(), session[3] ?? '');
    const choices = CHOICES_PATH.exec(path);
    return choices && request.method === 'PUT' ? rememberChoice(profileId, choices[1], request.body as RememberChoiceChange) : undefined;
}
