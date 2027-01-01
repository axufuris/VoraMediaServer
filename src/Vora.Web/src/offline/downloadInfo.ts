import type { BookDetails, ReadingState } from '../api/Books/bookService';
import type { ComicIssueDetails, ComicReadingState } from '../api/Comics/comicService';
import type { SavedDownload } from '../desktop/desktopBridge';

export type DownloadType = 'EBook' | 'Comic' | 'Audiobook';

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
    group: { id: string; title: string } | null;
    coverUrl: string | null;
    coverName: string | null;
    packageName: string | null;
    parts: DownloadPart[];
    lengthSeconds: number;
    timesFinished: number;
}

export type TitleState = ReadingState | ComicReadingState;
export type TitleDetails = BookDetails | ComicIssueDetails;

export interface DownloadedTitle {
    download: SavedDownload;
    info: DownloadInfo;
    state: TitleState | null;
}

export const DETAILS_TEXT = 'details.json';
export const STATE_TEXT = 'state.json';
export const BOOKMARKS_TEXT = 'bookmarks.json';
export const ANNOTATIONS_TEXT = 'annotations.json';

export const downloadKey = (id: string): string => `media-${id.toLowerCase()}`;

export const isBookDetails = (details: TitleDetails): details is BookDetails => 'format' in details;

export const isBookState = (state: TitleState): state is ReadingState => 'bookId' in state;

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

export function describeTitle(details: TitleDetails): Pick<DownloadInfo, 'id' | 'type' | 'title' | 'line' | 'group' | 'coverUrl' | 'lengthSeconds' | 'timesFinished'> {
    const shared = { id: details.id, type: typeOf(details), title: details.title, coverUrl: details.coverUrl ?? null, timesFinished: details.state.timesFinished };
    if (isBookDetails(details)) {
        return {
            ...shared,
            line: details.authors ?? '',
            group: details.seriesId && details.seriesName ? { id: details.seriesId, title: details.seriesName } : null,
            lengthSeconds: details.lengthSeconds,
        };
    }
    return { ...shared, line: details.storyTitle ?? details.publisher ?? '', group: { id: details.seriesId, title: details.seriesTitle }, lengthSeconds: 0 };
}
