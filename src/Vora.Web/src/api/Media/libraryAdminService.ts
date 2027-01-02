import { apiClient } from '../client';
import type { MarkerSource, MediaLibrary } from './libraryService';

export type MediaMatchSource = 'tmdb' | 'tvdb' | 'imdb';

export interface MediaMatchFiles {
    fileNames: string[];
    folderNames: string[];
}

export interface MediaMatchCandidate {
    source: MediaMatchSource;
    externalId: string;
    title: string;
    year?: number | null;
    overview?: string | null;
    posterUrl?: string | null;
    providerName: string;
}

export interface MediaMatchResult {
    mediaItemId: string;
    mergedDuplicate: boolean;
}

export interface UpdateMediaRequest {
    title: string;
    sortTitle?: string;
    overview?: string;
    contentRating?: string;
    releaseDate?: string;
    posterUrl?: string;
    backgroundUrl?: string;
    logoUrl?: string;
    thirdPartyRating1ProviderId?: string;
    thirdPartyRating2ProviderId?: string;
    artworkProviderId?: string;
    lockedFields: string[];
}

export interface UpdateSeasonRequest {
    title?: string;
    overview?: string;
    posterUrl?: string;
    lockedFields: string[];
}

export interface CreateLibraryRequest {
    name: string;
    type: number;
    folderPaths: string[];
    scannerRegex?: string;
    excludeFilters?: string[];
    enableRealTimeWatching: boolean;
    findExtras: boolean;
    onlyShowTrailers: boolean;
    enableVideoPreviewThumbnails: boolean;
    enableCreditsDetection: boolean;
    enablePreviewDetection: boolean;
    minimumCollectionSize: number;
    metadataProviderId: string;
    thirdPartyRating1ProviderId?: string;
    thirdPartyRating2ProviderId?: string;
    artworkProviderId?: string;
    episodeSorting: number;
    episodeOrder: number;
    useSeasonTitles: boolean;
    seasonsDisplay: number;
    enableIntroDetection: boolean;
    markerSource: MarkerSource;
    findMarkersOnPlayback: boolean;
    localMetadataMode: number;
    preferLocalArtwork: boolean;
    enableReadAlong?: boolean;
    saveReadAlongBesideBooks?: boolean;
    readComicTextAhead?: boolean;
    hideProtectedBooks?: boolean;
    defaultAgeRating?: string | null;
}

export type UpdateLibraryRequest = Omit<MediaLibrary, 'id' | 'type' | 'isBeingWatched'>;

export interface ThumbnailCoverageVM {
    total: number;
    withThumbnails: number;
}

export interface ThumbnailsLockVM {
    locked: boolean;
}

export interface ComicTextCoverageVM {
    total: number;
    ready: number;
    couldNotBeRead: number;
    isRunning: boolean;
    isWaiting: boolean;
    hasFiles: boolean;
}

export interface MarkerCoverageVM {
    libraryId: string;
    libraryName: string;
    totalItems: number;
    itemsWithAnyMarker: number;
    itemsWithIntro: number;
    itemsWithCredits: number;
    itemsWithCreditsScene: number;
    itemsWithRecap: number;
    itemsWithPreview: number;
    itemsMissingDuration: number;
}

export type EpisodeNameOutcome = 'Name' | 'Document' | 'Guess' | 'Unreadable';

export interface EpisodeNamePreviewFileVM {
    path: string;
    outcome: EpisodeNameOutcome;
    season?: number | null;
    episode?: number | null;
    endEpisode?: number | null;
    title?: string | null;
}

export interface EpisodeNamePreviewVM {
    patternProblem?: string | null;
    filesFound: number;
    moreFilesThanChecked: boolean;
    readFromName: number;
    readFromDocument: number;
    guessed: number;
    unreadable: number;
    automaticUnreadable?: number | null;
    automaticReadsDifferently?: number | null;
    files: EpisodeNamePreviewFileVM[];
}

export interface PreviewEpisodeFileNamesRequest {
    folderPaths: string[];
    scannerRegex?: string | null;
    excludeFilters?: string[];
}

export type BookNameOutcome = 'Pattern' | 'Automatic' | 'TitleOnly';

export interface BookNamePreviewFileVM {
    path: string;
    outcome: BookNameOutcome;
    title: string;
    author?: string | null;
    narrator?: string | null;
    series?: string | null;
    number?: string | null;
    year?: number | null;
}

export interface BookNamePreviewVM {
    patternProblem?: string | null;
    titlesFound: number;
    moreFilesThanChecked: boolean;
    readByPattern: number;
    readAutomatically: number;
    titleOnly: number;
    automaticReadsDifferently?: number | null;
    files: BookNamePreviewFileVM[];
}

export interface PreviewBookFileNamesRequest extends PreviewEpisodeFileNamesRequest {
    type: string;
}

export interface SharedFolderVM {
    libraryId: string;
    libraryName: string;
    libraryType: string;
    folderPath: string;
    otherFolderPath: string;
    overlap: 'Same' | 'Inside' | 'Around';
}

export interface FindSharedFoldersRequest {
    type: string;
    folderPaths: string[];
    excludeFilters?: string[];
    libraryId?: string;
}

export const libraryAdminService = {
    previewBookFileNames: async (request: PreviewBookFileNamesRequest, serverId?: string): Promise<BookNamePreviewVM> =>
        (await apiClient.post<BookNamePreviewVM, PreviewBookFileNamesRequest>('/libraries/book-names/preview', request, { serverId })).data,

    findSharedFolders: async (request: FindSharedFoldersRequest, serverId?: string): Promise<SharedFolderVM[]> =>
        (await apiClient.post<SharedFolderVM[], FindSharedFoldersRequest>('/libraries/shared-folders', request, { serverId })).data,

    leaveOutFolder: async (libraryId: string, folderPath: string, serverId?: string): Promise<void> => {
        await apiClient.post(`/libraries/${libraryId}/left-out-folders`, { folderPath }, { serverId });
    },

    previewEpisodeFileNames: async (request: PreviewEpisodeFileNamesRequest, serverId?: string): Promise<EpisodeNamePreviewVM> => {
        const response = await apiClient.post<EpisodeNamePreviewVM, PreviewEpisodeFileNamesRequest>('/libraries/episode-names/preview', request, { serverId });
        return response.data;
    },

    createLibrary: async (request: CreateLibraryRequest, serverId?: string): Promise<string> => {
        const response = await apiClient.post<string>('/libraries', request, { serverId });
        return response.data;
    },

    updateLibrary: async (id: string, request: UpdateLibraryRequest, serverId?: string): Promise<void> => {
        await apiClient.put(`/libraries/${id}`, request, { serverId });
    },

    deleteLibrary: async (id: string, serverId?: string): Promise<void> => {
        await apiClient.delete(`/libraries/${id}`, { serverId });
    },

    triggerScan: async (libraryId: string, serverId?: string): Promise<void> => {
        await apiClient.post(`/libraries/${libraryId}/scan`, null, { serverId });
    },

    refreshMetadata: async (libraryId: string, force: boolean = false, serverId?: string): Promise<void> => {
        await apiClient.post(`/libraries/${libraryId}/metadata?force=${force}`, null, { serverId });
    },

    refreshRatings: async (libraryId: string, force: boolean = false, serverId?: string): Promise<void> => {
        await apiClient.post(`/libraries/${libraryId}/ratings?force=${force}`, null, { serverId });
    },

    refreshActorMetadata: async (serverId?: string): Promise<void> => {
        await apiClient.post('/metadata/actors/refresh', null, { serverId });
    },

    resolveTvdbIds: async (serverId?: string): Promise<void> => {
        await apiClient.post('/metadata/resolve-tvdb-ids', null, { serverId });
    },

    mergeDuplicateShows: async (serverId?: string): Promise<void> => {
        await apiClient.post('/admin/dedupe/merge-duplicate-shows', null, { serverId });
    },

    toggleWatch: async (libraryId: string, enable: boolean, serverId?: string): Promise<void> => {
        await apiClient.post(`/libraries/${libraryId}/watchfolder?enable=${enable}`, null, { serverId });
    },

    updateMediaItem: async (id: string, request: UpdateMediaRequest, serverId?: string): Promise<void> => {
        await apiClient.put(`/media/${id}`, request, { serverId });
    },

    deleteMediaItem: async (id: string, serverId?: string): Promise<void> => {
        await apiClient.delete(`/media/${id}`, { serverId });
    },

    updateSeason: async (id: string, request: UpdateSeasonRequest, serverId?: string): Promise<void> => {
        await apiClient.put(`/seasons/${id}`, request, { serverId });
    },

    refreshItemMetadata: async (mediaItemId: string, force: boolean = false, serverId?: string): Promise<void> => {
        await apiClient.post(`/media/${mediaItemId}/metadata?force=${force}`, null, { serverId });
    },

    getMatchFiles: async (mediaItemId: string, serverId?: string): Promise<MediaMatchFiles> => {
        const response = await apiClient.get<MediaMatchFiles>(`/media/${mediaItemId}/match/files`, { serverId });
        return response.data;
    },

    searchMatchCandidates: async (mediaItemId: string, query?: string, year?: number, serverId?: string): Promise<MediaMatchCandidate[]> => {
        const params = new URLSearchParams();
        if (query?.trim()) params.set('query', query.trim());
        if (year) params.set('year', String(year));
        const suffix = params.toString() ? `?${params.toString()}` : '';
        const response = await apiClient.get<MediaMatchCandidate[]>(`/media/${mediaItemId}/match/candidates${suffix}`, { serverId });
        return response.data;
    },

    applyMatch: async (mediaItemId: string, source: MediaMatchSource, externalId: string, serverId?: string): Promise<MediaMatchResult> => {
        const response = await apiClient.post<MediaMatchResult>(`/media/${mediaItemId}/match`, { source, externalId }, { serverId });
        return response.data;
    },

    clearMatch: async (mediaItemId: string, serverId?: string): Promise<void> => {
        await apiClient.delete(`/media/${mediaItemId}/match`, { serverId });
    },

    removeMetadata: async (mediaItemId: string, serverId?: string): Promise<void> => {
        await apiClient.delete(`/media/${mediaItemId}/metadata`, { serverId });
    },

    splitVersions: async (mediaItemId: string, serverId?: string): Promise<void> => {
        await apiClient.post(`/media/${mediaItemId}/versions/split`, null, { serverId });
    },

    combineVersions: async (mediaItemId: string, serverId?: string): Promise<{ mediaItemId: string }> => {
        const { data } = await apiClient.delete<{ mediaItemId: string }>(`/media/${mediaItemId}/versions/split`, { serverId });
        return data;
    },

    analyzeMedia: async (mediaItemId: string, serverId?: string): Promise<void> => {
        await apiClient.post(`/media/${mediaItemId}/analyze`, null, { serverId });
    },

    triggerMediaScan: async (mediaItemId: string, serverId?: string): Promise<void> => {
        await apiClient.post(`/media/${mediaItemId}/scan`, null, { serverId });
    },

    analyzeLibrary: async (libraryId: string, force: boolean = false, serverId?: string): Promise<void> => {
        await apiClient.post(`/libraries/${libraryId}/analyze?force=${force}`, null, { serverId });
    },

    getLibraryMarkerCoverage: async (libraryId: string, serverId?: string): Promise<MarkerCoverageVM> => {
        const response = await apiClient.get<MarkerCoverageVM>(`/libraries/${libraryId}/marker-coverage`, { serverId });
        return response.data;
    },

    getComicTextCoverage: async (libraryId: string, serverId?: string): Promise<ComicTextCoverageVM> => {
        const response = await apiClient.get<ComicTextCoverageVM>(`/libraries/${libraryId}/comic-text`, { serverId });
        return response.data;
    },

    readComicText: async (libraryId: string, serverId?: string): Promise<void> => {
        await apiClient.post(`/libraries/${libraryId}/comic-text`, null, { serverId });
    },

    getLibraryThumbnailCoverage: async (libraryId: string, serverId?: string): Promise<ThumbnailCoverageVM> => {
        const response = await apiClient.get<ThumbnailCoverageVM>(`/libraries/${libraryId}/thumbnails/coverage`, { serverId });
        return response.data;
    },

    removeLibraryMarkers: async (libraryId: string, serverId?: string): Promise<void> => {
        await apiClient.post(`/libraries/${libraryId}/markers/remove`, null, { serverId });
    },

    removeLibraryThumbnails: async (libraryId: string, serverId?: string): Promise<void> => {
        await apiClient.post(`/libraries/${libraryId}/thumbnails/remove`, null, { serverId });
    },

    regenerateLibraryThumbnails: async (libraryId: string, force = false, serverId?: string): Promise<void> => {
        await apiClient.post(`/libraries/${libraryId}/thumbnails/regenerate${force ? '?force=true' : ''}`, null, { serverId });
    },

    regenerateMediaItemThumbnails: async (mediaItemId: string, serverId?: string): Promise<void> => {
        await apiClient.post(`/media/${mediaItemId}/thumbnails/regenerate`, null, { serverId });
    },

    getThumbnailsLock: async (mediaItemId: string, serverId?: string): Promise<ThumbnailsLockVM> => {
        const response = await apiClient.get<ThumbnailsLockVM>(`/media/${mediaItemId}/thumbnails/lock`, { serverId });
        return response.data;
    },

    setThumbnailsLock: async (mediaItemId: string, locked: boolean, serverId?: string): Promise<ThumbnailsLockVM> => {
        const response = await apiClient.put<ThumbnailsLockVM>(`/media/${mediaItemId}/thumbnails/lock`, { locked }, { serverId });
        return response.data;
    }
};