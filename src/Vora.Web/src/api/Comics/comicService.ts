import { apiClient, sendWhileLeaving } from '../client';
import type { CatalogCredit } from '../Books/bookService';
import { serverAddress } from '../../utils/serverAddress';

export type ComicStatus = 'NotStarted' | 'InProgress' | 'Finished';
export type ComicSeriesSort = 'Title' | 'StartYear' | 'RecentlyAdded' | 'RecentlyRead';
export type ComicDirection = 'LeftToRight' | 'RightToLeft';
export type ComicTopicKind = 'StoryArc' | 'Character' | 'Team';
export type ComicUpNextKind = 'Start' | 'Continue' | 'Next' | 'ReadAgain';
export type ComicIssueKind =
    | 'Issue'
    | 'Chapter'
    | 'Annual'
    | 'Special'
    | 'OneShot'
    | 'Volume'
    | 'TradePaperback'
    | 'Hardcover'
    | 'Omnibus'
    | 'GraphicNovel';

export interface ComicSeriesItem {
    id: string;
    libraryId: string;
    title: string;
    coverUrl?: string | null;
    startYear?: number | null;
    publisher?: string | null;
    issues: number;
    collectedEditions: number;
    unread: number;
    addedAt: string;
    lastReadAt?: string | null;
}

export interface ComicIssueItem {
    id: string;
    libraryId: string;
    seriesId: string;
    seriesTitle: string;
    runId: string;
    kind: ComicIssueKind;
    isCollected: boolean;
    title: string;
    number?: string | null;
    numberEnd?: string | null;
    volumeNumber?: number | null;
    volumeNumberEnd?: number | null;
    storyTitle?: string | null;
    coverUrl?: string | null;
    releaseDate?: string | null;
    readingOrder: number;
    pageCount: number;
    pageIndex: number;
    progress: number;
    isFinished: boolean;
    addedAt: string;
    hidesSpoilers?: boolean;
}

export interface ComicRun {
    id: string;
    title: string;
    volumeNumber?: number | null;
    startYear?: number | null;
    publisher?: string | null;
    issues: number;
    unread: number;
}

export interface ComicPerson {
    id: string;
    name: string;
    imageUrl?: string | null;
    roles: string[];
    issues: number;
    series: number;
}

export interface ComicTopic {
    id: string;
    kind: ComicTopicKind;
    name: string;
    imageUrl?: string | null;
    issues: number;
    series: number;
}

export interface ComicPublisher {
    name: string;
    coverUrl?: string | null;
    series: number;
}

export interface MisnamedComicFile {
    issueId: string;
    seriesId: string;
    filePath: string;
    filedAs: string;
    volumeNumber?: number | null;
    volumeYear?: number | null;
    sharesItsNumber: boolean;
}

export interface ComicUpNext {
    kind: ComicUpNextKind;
    issue: ComicIssueItem;
}

export interface ComicSeriesDetails extends ComicSeriesItem {
    overview?: string | null;
    ageRating?: string | null;
    myRating?: number | null;
    serverAdminRating?: number | null;
    direction: ComicDirection;
    runs: ComicRun[];
    people: ComicPerson[];
    topics: ComicTopic[];
    upNext?: ComicUpNext | null;
    credits?: CatalogCredit[];
}

export interface ComicVersion {
    id: string;
    format?: string | null;
    sizeBytes: number;
}

export interface ComicReadingState {
    issueId: string;
    pageIndex: number;
    progress: number;
    isFinished: boolean;
    timesFinished: number;
    deviceName?: string | null;
    startedAt?: string | null;
    finishedAt?: string | null;
    lastReadAt?: string | null;
}

export interface ComicIssueDetails extends ComicIssueItem {
    overview?: string | null;
    publisher?: string | null;
    ageRating?: string | null;
    myRating?: number | null;
    serverAdminRating?: number | null;
    direction: ComicDirection;
    people: ComicPerson[];
    topics: ComicTopic[];
    versions: ComicVersion[];
    previous?: ComicIssueItem | null;
    next?: ComicIssueItem | null;
    state: ComicReadingState;
    credits?: CatalogCredit[];
}

export interface ComicMatch {
    providerId: string;
    providerName: string;
    externalId: string;
    name: string;
    startYear?: number | null;
    publisher?: string | null;
    seriesType?: string | null;
    issues?: number | null;
    coverUrl?: string | null;
}

export interface ComicMatches {
    name: string;
    year?: number | null;
    matches: ComicMatch[];
    unavailable: string[];
}

export interface ComicPage {
    index: number;
    width: number;
    height: number;
    isDoublePage: boolean;
    smallUrl: string;
    mediumUrl: string;
    largeUrl: string;
    isCredits: boolean;
    panelsUrl?: string | null;
    textUrl?: string | null;
}

export interface ComicPanel {
    left: number;
    top: number;
    width: number;
    height: number;
}

export interface ComicTextRegion extends ComicPanel {
    kind: 'Speech' | 'Caption' | 'Sound';
    text: string;
    panel?: number | null;
}

export interface ComicPages {
    issueId: string;
    versionId: string;
    direction: ComicDirection;
    startPage: number;
    expiresAt: string;
    pages: ComicPage[];
}

export interface ContinueReadingComic {
    kind: 'Continue' | 'Next';
    issue: ComicIssueItem;
    lastReadAt: string;
}

export interface ComicHistoryEntry {
    id: string;
    issueId: string;
    seriesId: string;
    seriesTitle: string;
    title: string;
    coverUrl?: string | null;
    startedAt: string;
    lastReadAt: string;
    finishedAt?: string | null;
    progress: number;
    deviceName?: string | null;
}

export interface ComicHistoryPage {
    total: number;
    canRemove: boolean;
    items: ComicHistoryEntry[];
}

export interface ComicPlace {
    pageIndex: number;
    secondsAgo?: number;
    voice?: string;
}

export interface ComicSeriesQuery {
    libraryId?: string;
    personId?: string;
    topicId?: string;
    publisher?: string;
    search?: string;
    status?: ComicStatus;
    unmatched?: boolean;
    favorite?: boolean;
    sort?: ComicSeriesSort;
    descending?: boolean;
    skip?: number;
    take?: number;
}

export interface ComicIssueQuery {
    libraryId?: string;
    favorite?: boolean;
    seriesId?: string;
    runId?: string;
    personId?: string;
    topicId?: string;
    collected?: boolean;
    skip?: number;
    take?: number;
}

interface Listing<T> {
    total: number;
    items: T[];
}

const PAGE_SIZE = 200;
const FIRST_OPENING_MS = 90_000;

async function everyPage<T>(load: (skip: number) => Promise<Listing<T>>): Promise<T[]> {
    const first = await load(0);
    const skips = Array.from({ length: Math.max(0, Math.ceil(first.total / PAGE_SIZE) - 1) }, (_, page) => (page + 1) * PAGE_SIZE);
    const rest = await Promise.all(skips.map(load));
    return [first, ...rest].flatMap(page => page.items);
}

const mark = (action: string) => async (issueId: string, serverId?: string): Promise<ComicReadingState> =>
    (await apiClient.post<ComicReadingState>(`/comics/issues/${issueId}/${action}`, undefined, { serverId })).data;

export interface ComicPictureCredits {
    storyArcs: CatalogCredit[];
    characters: CatalogCredit[];
    teams: CatalogCredit[];
    creators: CatalogCredit[];
}

export const comicService = {
    getSeriesList: async (query: ComicSeriesQuery, serverId?: string): Promise<Listing<ComicSeriesItem>> =>
        (await apiClient.get<Listing<ComicSeriesItem>>('/comics/series', { params: { ...query }, serverId })).data,

    getAllSeries: (query: ComicSeriesQuery, serverId?: string): Promise<ComicSeriesItem[]> =>
        everyPage(skip => comicService.getSeriesList({ ...query, skip, take: PAGE_SIZE }, serverId)),

    getSeries: async (seriesId: string, serverId?: string): Promise<ComicSeriesDetails> =>
        (await apiClient.get<ComicSeriesDetails>(`/comics/series/${seriesId}`, { serverId })).data,

    getAllIssues: (query: ComicIssueQuery, serverId?: string): Promise<ComicIssueItem[]> =>
        everyPage(async skip => (await apiClient.get<Listing<ComicIssueItem>>('/comics/issues', { params: { ...query, skip, take: PAGE_SIZE }, serverId })).data),

    getIssue: async (issueId: string, serverId?: string): Promise<ComicIssueDetails> =>
        (await apiClient.get<ComicIssueDetails>(`/comics/issues/${issueId}`, { serverId })).data,

    getPeople: async (libraryId: string, serverId?: string, favorite?: boolean): Promise<ComicPerson[]> =>
        (await apiClient.get<ComicPerson[]>('/comics/people', { params: { libraryId, favorite }, serverId })).data,

    getTopics: async (libraryId: string, kind: ComicTopicKind, serverId?: string): Promise<ComicTopic[]> =>
        (await apiClient.get<ComicTopic[]>('/comics/topics', { params: { libraryId, kind }, serverId })).data,

    getPictureCredits: async (libraryId: string, serverId?: string): Promise<ComicPictureCredits | null> => {
        try {
            return (await apiClient.get<ComicPictureCredits>('/comics/picture-credits', { params: { libraryId }, serverId })).data;
        } catch {
            return null;
        }
    },

    getPublishers: async (libraryId: string, serverId?: string): Promise<ComicPublisher[]> =>
        (await apiClient.get<ComicPublisher[]>('/comics/publishers', { params: { libraryId }, serverId })).data,

    getMisnamedFiles: async (libraryId: string, serverId?: string): Promise<MisnamedComicFile[]> =>
        (await apiClient.get<MisnamedComicFile[]>('/comics/misnamed-files', { params: { libraryId }, serverId })).data,

    getPages: async (issueId: string, versionId?: string, serverId?: string): Promise<ComicPages> => {
        const { data } = await apiClient.get<ComicPages>(`/comics/issues/${issueId}/pages`, { params: versionId ? { versionId } : {}, serverId, timeout: FIRST_OPENING_MS });
        return {
            ...data,
            pages: data.pages.map(page => ({
                ...page,
                smallUrl: serverAddress(page.smallUrl, serverId),
                mediumUrl: serverAddress(page.mediumUrl, serverId),
                largeUrl: serverAddress(page.largeUrl, serverId),
            })),
        };
    },

    getState: async (issueId: string, serverId?: string): Promise<ComicReadingState> =>
        (await apiClient.get<ComicReadingState>(`/comics/issues/${issueId}/state`, { serverId })).data,

    savePlace: async (issueId: string, place: ComicPlace, serverId?: string): Promise<ComicReadingState> =>
        (await apiClient.post<ComicReadingState>(`/comics/issues/${issueId}/progress`, place, { serverId })).data,

    savePlaceWhileLeaving: (issueId: string, place: ComicPlace, serverId?: string): void =>
        sendWhileLeaving('POST', `/comics/issues/${issueId}/progress`, place, serverId),

    markFinished: mark('finished'),
    startOver: mark('start-over'),
    hideFromContinueReading: mark('hide'),

    markUnfinished: async (issueId: string, serverId?: string): Promise<ComicReadingState> =>
        (await apiClient.delete<ComicReadingState>(`/comics/issues/${issueId}/finished`, { serverId })).data,

    markSeries: async (seriesId: string, finished: boolean, throughIssueId?: string, serverId?: string): Promise<void> => {
        await apiClient.post(`/comics/series/${seriesId}/finished`, { finished, throughIssueId }, { serverId });
    },

    findMatches: async (runId: string, name: string, year: string, serverId?: string): Promise<ComicMatches> =>
        (await apiClient.get<ComicMatches>(`/comics/runs/${runId}/matches`, { params: { name: name || undefined, year: year || undefined }, serverId })).data,

    chooseMatch: async (runId: string, match: ComicMatch, serverId?: string): Promise<void> => {
        await apiClient.post(`/comics/runs/${runId}/match`, { providerId: match.providerId, externalId: match.externalId }, { serverId });
    },

    refreshDetails: async (seriesId: string, serverId?: string): Promise<void> => {
        await apiClient.post(`/comics/series/${seriesId}/refresh-details`, undefined, { serverId });
    },

    getPanels: async (panelsUrl: string, rightToLeft: boolean, serverId?: string): Promise<ComicPanel[]> =>
        (await apiClient.get<{ panels: ComicPanel[] }>(panelsUrl.replace(/^\/api|\?.*$/g, ''), { params: { rightToLeft }, serverId })).data.panels,

    getText: async (textUrl: string, rightToLeft: boolean, serverId?: string): Promise<ComicTextRegion[]> =>
        (await apiClient.get<{ regions: ComicTextRegion[] }>(textUrl.replace(/^\/api|\?.*$/g, ''), { params: { rightToLeft }, serverId })).data.regions,

    savePanels: async (issueId: string, versionId: string, index: number, panels: ComicPanel[] | null, serverId?: string): Promise<void> => {
        await apiClient.put(`/comics/issues/${issueId}/versions/${versionId}/pages/${index}/panels`, { panels }, { serverId });
    },

    saveCredits: async (issueId: string, versionId: string, index: number, isCredits: boolean, serverId?: string): Promise<void> => {
        await apiClient.put(`/comics/issues/${issueId}/versions/${versionId}/pages/${index}/credits`, { isCredits }, { serverId });
    },

    getHistory: async (skip: number, take: number, serverId?: string): Promise<ComicHistoryPage> =>
        (await apiClient.get<ComicHistoryPage>('/comics/history', { params: { skip, take }, serverId })).data,
};
