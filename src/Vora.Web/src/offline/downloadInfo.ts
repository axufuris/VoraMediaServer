import type { BookDetails, ReadingState } from '../api/Books/bookService';
import type { ComicIssueDetails, ComicReadingState } from '../api/Comics/comicService';
import type { DownloadKind, DownloadQuality } from '../api/Downloads/downloadService';
import type { SavedDownload } from '../desktop/desktopBridge';

export type DownloadType = 'EBook' | 'Comic' | 'Audiobook' | 'Track' | 'Podcast' | 'Movie' | 'Episode' | 'HomeVideo' | 'Recording';

export interface DownloadGroupName {
    id: string;
    title: string;
}

export interface CommercialBreak {
    start: number;
    end: number;
}

export interface DownloadPart {
    name: string;
    startSeconds: number;
    durationSeconds: number;
}

export interface DownloadInfo {
    id: string;
    type: DownloadType;
    title: string;
    line: string;
    version: string | null;
    serverState: 'Ok' | 'Gone' | 'Newer';
    group: DownloadGroupName | null;
    place?: number | null;
    feedId?: string;
    seasonId?: string;
    quality?: DownloadQuality;
    keptFor?: string;
    commercials?: CommercialBreak[];
    coverUrl: string | null;
    coverName: string | null;
    backdropName?: string | null;
    packageName: string | null;
    parts: DownloadPart[];
    lengthSeconds: number;
    timesFinished: number;
}

export interface EpisodeState {
    episodeId: string;
    positionSeconds: number;
    progress: number;
    isFinished: boolean;
    timesFinished: number;
    lastListenedAt?: string | null;
}

export type TitleState = ReadingState | ComicReadingState | EpisodeState;
export type TitleDetails = BookDetails | ComicIssueDetails;

export interface DownloadedTitle {
    download: SavedDownload;
    info: DownloadInfo;
    state: TitleState | null;
}

export const DETAILS_TEXT = 'details.json';
export const STATE_TEXT = 'state.json';
export const BOOKMARKS_TEXT = 'bookmarks.json';
export const PREFERENCES_TEXT = 'preferences.json';
export const ANNOTATIONS_TEXT = 'annotations.json';

export const downloadKey = (id: string): string => `media-${id.toLowerCase()}`;

export const isBookDetails = (details: TitleDetails): details is BookDetails => 'format' in details;

export const isBookState = (state: TitleState): state is ReadingState => 'bookId' in state;

export const isComicState = (state: TitleState): state is ComicReadingState => 'pageIndex' in state;

export const isEpisodeState = (state: TitleState): state is EpisodeState => 'episodeId' in state;

export interface TitleTexts {
    description: Omit<DownloadInfo, 'version' | 'serverState' | 'coverName' | 'backdropName' | 'packageName' | 'parts'>;
    state: TitleState | null;
    texts: [name: string, value: object][];
}

const KINDS: Partial<Record<DownloadType, DownloadKind>> = { Podcast: 'PodcastEpisode', Recording: 'Recording' };

export const kindOf = (type: DownloadType): DownloadKind => KINDS[type] ?? 'Media';

export const isVideo = (type: DownloadType): boolean => type === 'Movie' || type === 'Episode' || type === 'HomeVideo' || type === 'Recording';

export const isWatched = (type: DownloadType): boolean => isVideo(type) && type !== 'Recording';

export const isSound = (type: DownloadType): boolean => type === 'Audiobook' || type === 'Track' || type === 'Podcast';

export function episodeState(episodeId: string, positionSeconds: number, isPlayed: boolean, lengthSeconds: number, before?: EpisodeState | null, at?: string | null): EpisodeState {
    return {
        episodeId,
        positionSeconds: isPlayed ? 0 : positionSeconds,
        progress: isPlayed ? 1 : lengthSeconds > 0 ? Math.min(1, positionSeconds / lengthSeconds) : 0,
        isFinished: isPlayed,
        timesFinished: (before?.timesFinished ?? 0) + (isPlayed && before && !before.isFinished ? 1 : 0),
        lastListenedAt: at ?? before?.lastListenedAt ?? null,
    };
}

export function parseInfo(download: SavedDownload): DownloadInfo | null {
    try {
        const info = JSON.parse(download.info) as DownloadInfo;
        return info.id && info.type && Array.isArray(info.parts) ? info : null;
    } catch {
        return null;
    }
}

export const typeOf = (details: TitleDetails): DownloadType =>
    !isBookDetails(details) ? 'Comic' : details.format === 'EBook' ? 'EBook' : 'Audiobook';

export function describeTitle(details: TitleDetails): Pick<DownloadInfo, 'id' | 'type' | 'title' | 'line' | 'group' | 'place' | 'coverUrl' | 'lengthSeconds' | 'timesFinished'> {
    const shared = { id: details.id, type: typeOf(details), title: details.title, coverUrl: details.coverUrl ?? null, timesFinished: details.state.timesFinished };
    if (isBookDetails(details)) {
        return {
            ...shared,
            line: details.authors ?? '',
            group: details.seriesId && details.seriesName ? { id: details.seriesId, title: details.seriesName } : null,
            place: details.seriesPosition ?? null,
            lengthSeconds: details.lengthSeconds,
        };
    }
    return { ...shared, line: details.storyTitle ?? details.publisher ?? '', group: { id: details.seriesId, title: details.seriesTitle }, lengthSeconds: 0 };
}
