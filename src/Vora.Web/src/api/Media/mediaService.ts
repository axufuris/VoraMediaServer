import { apiClient } from '../client';
import type { TaggedPerson } from './videoPeopleService';
import type { LibraryItem } from './libraryService';

export interface MediaVideo {
    videoKey: string;
    name?: string;
    site?: string;
    type?: string;
    isOfficial: boolean;
    // A season page lists its show's videos after its own; these are the show's.
    fromShow?: boolean;
}

export interface MediaExtra {
    id: string;
    title: string;
    extraType: string;
    container?: string | null;
    thumbnailUrl?: string | null;
    // A season page lists its show's extras after its own; these are the show's.
    fromShow?: boolean;
}

// One trailer the Play trailer button can play: a file (an extra) or a link
// (a video), by id or key into the same page's extras and videos.
export interface TrailerOption {
    extraId?: string | null;
    videoKey?: string | null;
}

// The server's choice of trailers for a page, by how far the viewer has got
// into the show: the file played behind the hero (none keeps the image), and
// the Play trailer button's options, best first. Older servers send none.
export interface TrailerPick {
    backdropExtraId?: string | null;
    button: TrailerOption[];
}

export interface VideoTrack {
    id: string;
    codec?: string;
    profile?: string;
    hdrType?: string;
    dolbyVisionProfile?: number | null;
    bitDepth?: number;
    bitrateKbps?: number;
    width?: number;
    height?: number;
    isDefault?: boolean;
}

export interface AudioTrack {
    id: string;
    codec?: string;
    language?: string;
    channels?: number;
    title?: string;
    isDefault?: boolean;
    embeddedPosition?: number;
}

export interface SubtitleTrack {
    id: string;
    codec?: string;
    language?: string;
    title?: string;
    isForced?: boolean;
    isHearingImpaired?: boolean;
    isDefault?: boolean;
    isExternal?: boolean;
    isDownloaded?: boolean;
    embeddedPosition?: number | null;
}

export interface MediaPart {
    id: string;
    resolution?: string;
    edition?: string;
    versionName?: string;
    container?: string;
    durationSeconds?: number;
    fileSizeBytes?: number;
    bitrateKbps?: number;
    filePath: string;
    videoTracks?: VideoTrack[];
    audioTracks?: AudioTrack[];
    subtitleTracks?: SubtitleTrack[];
}

export interface CastMember {
    actorId: string;
    tmdbId: number;
    name: string;
    characterName?: string;
    profileImageUrl?: string;
    order: number;
    role: string;
}

export interface Season {
    id: string;
    seasonNumber: number;
    title: string;
    posterUrl?: string;
    episodeCount?: number;
    isPlayed?: boolean;
    unplayedItemCount?: number;
    serverAdminRating?: number;
    myRating?: number;
}

export interface Episode {
    id: string;
    seasonId?: string;
    seasonNumber?: number;
    episodeNumber: number;
    endEpisodeNumber?: number;
    title: string;
    overview?: string;
    posterUrl?: string;
    releaseDate?: string;
    durationMinutes?: number;
    isPlayed?: boolean;
    resumePositionSeconds?: number;
    serverAdminRating?: number;
    myRating?: number;
}

export interface SeasonDetails {
    id: string;
    seasonNumber: number;
    title?: string;
    overview?: string;
    posterUrl?: string;
    tvShowId: string;
    tvShowTitle: string;
    upcomingEpisodesJson?: string;
    episodes: Episode[];
    lockedFields?: string[];
}

export type MediaMarkerType = 'Intro' | 'Recap' | 'Preview' | 'Credits' | 'CreditsScene';

export type MediaMarkerOrigin = 'Detected' | 'Online' | 'Manual';

export interface MediaMarker {
    type: MediaMarkerType;
    startSeconds: number;
    endSeconds: number;
    order: number;
    origin?: MediaMarkerOrigin;
}

export interface MediaItem {
    id: string;
    title: string;
    sortTitle?: string;
    overview?: string;
    durationMinutes?: number;
    contentRating?: string;
    posterUrl?: string;
    backgroundUrl?: string;
    logoUrl?: string;
    releaseDate?: string;
    type: string;
    numberOfSeasons?: number;
    // How the library shows its seasons. Older servers send none of these.
    // A season's name, its own title or "Season N".
    seasonName?: string | null;
    // No season pills and no Seasons row.
    seasonsHidden?: boolean;
    // The show's own page lists every episode of every season, and its seasons
    // and episodes open there.
    episodesOnShow?: boolean;
    // Lists episodes newest first; `episodes` itself is in watching order.
    newestEpisodesFirst?: boolean;
    seasonNumber?: number;
    episodeNumber?: number;
    endEpisodeNumber?: number;
    isPlayed?: boolean;
    resumePositionSeconds?: number;
    unplayedItemCount?: number;
    libraryId: string;
    // In an Other Videos library. Older servers don't say.
    isHomeVideo?: boolean;
    people?: TaggedPerson[] | null;
    libraryArtworkProviderId?: string;
    enablePreviewDetection?: boolean;
    upcomingEpisodesJson?: string;
    collectionIds: string[];
    genres?: string[];
    studios?: string[];
    directors?: string[];
    seasons?: Season[];
    cast?: CastMember[];
    videos?: MediaVideo[];
    extras?: MediaExtra[];
    trailerPick?: TrailerPick | null;
    lockedFields?: string[];
    episodes?: Episode[];
    tvShowTitle?: string;
    tvShowOverview?: string;
    tvShowId?: string;
    seasonId?: string;
    thirdPartyRating1?: number;
    thirdPartyRating1Name?: string;
    thirdPartyRating2?: number;
    thirdPartyRating2Name?: string;
    serverAdminRating?: number;
    myRating?: number;
    mediaParts?: MediaPart[];
    markers?: MediaMarker[];
}

export interface UpNextItemVM {
    id: string;
    title: string;
    tvShowTitle?: string;
    seasonNumber?: number;
    episodeNumber?: number;
    endEpisodeNumber?: number;
    type: string;
    posterUrl?: string;
    backgroundUrl?: string;
    logoUrl?: string;
    overview?: string;
}

export interface RelatedListVM {
    title: string;
    items: UpNextItemVM[];
}

export interface RelatedRow {
    kind: 'Collection' | 'Similar';
    title: string;
    collectionId?: string | null;
    // The collection holds more than `items`, so there is a reason to open it.
    hasMore?: boolean;
    items: LibraryItem[];
}

export interface UpNextResultVM {
    nextItem?: UpNextItemVM;
    previousItem?: UpNextItemVM;
    relatedLists: RelatedListVM[];
}

export const mediaService = {
    getMediaItem: async (mediaItemId: string, serverId?: string): Promise<MediaItem> => {
        const response = await apiClient.get<MediaItem>(`/media/${mediaItemId}`, { serverId });
        return response.data;
    },

    getSeason: async (seasonId: string, serverId?: string): Promise<SeasonDetails> => {
        const response = await apiClient.get<SeasonDetails>(`/seasons/${seasonId}`, { serverId });
        return response.data;
    },

    markAsPlayed: async (mediaItemId: string, isPlayed: boolean, serverId?: string): Promise<void> => {
        await apiClient.post(`/media/${mediaItemId}/played?isPlayed=${isPlayed}`, null, { serverId });
    },

    setRating: async (mediaItemId: string, rating: number | null, serverId?: string): Promise<void> => {
        await apiClient.put(`/media/${mediaItemId}/rating`, { rating }, { serverId });
    },

    getUpNext: async (mediaId: string, contextType?: string, contextId?: string, serverId?: string): Promise<UpNextResultVM> => {
        const response = await apiClient.get<UpNextResultVM>(`/media/${mediaId}/up-next`, {
            params: { contextType, contextId, includeShows: true },
            serverId
        });
        return response.data;
    },

    // The rows under a title's page: its collections, then similar titles. A
    // server from before them answers 404.
    getRelated: async (mediaId: string, serverId?: string): Promise<RelatedRow[]> => {
        const response = await apiClient.get<RelatedRow[]>(`/media/${mediaId}/related`, { serverId });
        return response.data;
    },

    getMarkers: async (mediaItemId: string, serverId?: string): Promise<MediaMarker[]> => {
        const response = await apiClient.get<MediaMarker[]>(`/media/${mediaItemId}/markers`, { serverId });
        return response.data;
    },

    replaceMarkers: async (mediaItemId: string, markers: MediaMarker[], serverId?: string): Promise<void> => {
        await apiClient.put(`/media/${mediaItemId}/markers`, markers, { serverId });
    },

    getMarkersLocked: async (mediaItemId: string, serverId?: string): Promise<boolean> => {
        const response = await apiClient.get<{ locked: boolean }>(`/media/${mediaItemId}/markers/lock`, { serverId });
        return response.data.locked;
    },

    setMarkersLocked: async (mediaItemId: string, locked: boolean, serverId?: string): Promise<void> => {
        await apiClient.put(`/media/${mediaItemId}/markers/lock`, { locked }, { serverId });
    }
};
