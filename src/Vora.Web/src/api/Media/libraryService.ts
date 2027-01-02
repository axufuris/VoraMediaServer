import { apiClient } from '../client';

export type MarkerSource = 'ServerDetection' | 'OnlinePreferred' | 'OnlineOnly';

export interface MediaLibrary {
    id: string;
    name: string;
    type: string;
    folderPaths: string[];
    scanner: string;
    scannerRegex?: string;
    excludeFilters?: string[];
    findExtras: boolean;
    onlyShowTrailers: boolean;
    enableVideoPreviewThumbnails: boolean;
    enableCreditsDetection: boolean;
    enablePreviewDetection: boolean;
    episodeSorting: number;
    episodeOrder: number;
    useSeasonTitles: boolean;
    seasonsDisplay: number;
    enableIntroDetection: boolean;
    markerSource?: MarkerSource;
    findMarkersOnPlayback?: boolean;
    minimumCollectionSize: number;
    isBeingWatched: boolean;
    enableRealTimeWatching: boolean;
    metadataProviderId: string;
    thirdPartyRating1ProviderId?: string;
    thirdPartyRating2ProviderId?: string;
    artworkProviderId?: string;
    localMetadataMode: number;
    preferLocalArtwork: boolean;
    enableReadAlong?: boolean;
    saveReadAlongBesideBooks?: boolean;
    readComicTextAhead?: boolean;
    hideProtectedBooks?: boolean;
    defaultAgeRating?: string | null;
}

export interface LibrarySummary {
    id: string;
    name: string;
    type: string;
    isBeingWatched: boolean;
}

export interface LibraryItem {
    id: string;
    title: string;
    sortTitle?: string;
    releaseDate?: string;
    addedAt?: string;
    lastContentAddedAt?: string | null;
    type: string;
    tvShowTitle?: string;
    artist?: string | null;
    seasonNumber?: number;
    seasonName?: string;
    episodeNumber?: number;
    endEpisodeNumber?: number;
    edition?: string;
    posterUrl?: string;
    backgroundUrl?: string;
    logoUrl?: string;
    contentRating?: string;
    resolution?: string;
    durationSeconds?: number;
    numberOfSeasons?: number;
    libraryId: string;
    timelineOrder?: number;
    isPlayed?: boolean;
    unplayedItemCount?: number;
    serverAdminRating?: number;
    thirdPartyRating1?: number;
    thirdPartyRating1Name?: string;
    thirdPartyRating2?: number;
    thirdPartyRating2Name?: string;
    myRating?: number;
    genres?: string[];
    networks?: string[] | null;
    personIds?: string[] | null;
}

export const libraryService = {
    getLibraries: async (serverId?: string): Promise<LibrarySummary[]> => {
        const response = await apiClient.get<LibrarySummary[]>('/libraries', { serverId });
        return response.data;
    },

    getLibraryById: async (id: string, serverId?: string): Promise<MediaLibrary> => {
        const response = await apiClient.get<MediaLibrary>(`/libraries/${id}`, { serverId });
        return response.data;
    },

    getLibraryMedia: async (libraryId: string, serverId?: string): Promise<LibraryItem[]> => {
        const response = await apiClient.get<LibraryItem[]>(`/libraries/${libraryId}/media`, { serverId });
        return response.data;
    }
};
