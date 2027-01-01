import { apiClient, getResponseStatus } from '../client';
import type { BookListItem } from '../Books/bookService';
import type { ComicIssueItem } from '../Comics/comicService';
import type { ArtistTrackVM } from './musicService';

export type PlaylistMediaType = 'Mixed' | 'Music' | 'Movies' | 'Shows' | 'Books' | 'Audiobooks' | 'Comics';

export type SmartPlaylistField =
    | 'Title' | 'Artist' | 'AlbumTitle' | 'AlbumArtist' | 'Genre' | 'Year'
    | 'DurationSeconds' | 'ContentRating' | 'PlayCount' | 'LastPlayedAt'
    | 'DateAdded' | 'Liked' | 'TrackNumber' | 'DiscNumber' | 'LibraryId' | 'IsCompilation'
    | 'ReleaseYear' | 'ShowTitle' | 'SeasonNumber' | 'EpisodeNumber' | 'IsWatched' | 'Rating'
    | 'ServerAdminRating' | 'MyRating' | 'AudienceRating' | 'Network'
    | 'Author' | 'Narrator' | 'Series' | 'SeriesNumber' | 'Publisher' | 'Language' | 'PageCount'
    | 'IsFinished' | 'InProgress' | 'IsFavorite' | 'StoryArc' | 'Character';

export type SmartPlaylistOperator =
    | 'Equals' | 'NotEquals' | 'Contains' | 'NotContains' | 'StartsWith' | 'EndsWith'
    | 'GreaterThan' | 'LessThan' | 'Between'
    | 'InLastDays' | 'NotInLastDays'
    | 'IsNull' | 'IsNotNull';

export type SmartPlaylistSortBy =
    | 'Random' | 'Title' | 'ArtistName' | 'AlbumTitle' | 'Year'
    | 'DateAdded' | 'LastPlayedAt' | 'PlayCount' | 'DurationSeconds' | 'Author' | 'Series';

export type SmartPlaylistSortDirection = 'Asc' | 'Desc';

export type SmartPlaylistMatch = 'All' | 'Any';

export interface SmartPlaylistRule {
    field: SmartPlaylistField;
    operator: SmartPlaylistOperator;
    value?: string;
    secondValue?: string;
}

export interface SmartPlaylistRuleGroup {
    match: SmartPlaylistMatch;
    rules: SmartPlaylistRule[];
    groups: SmartPlaylistRuleGroup[];
}

export interface SmartPlaylistDefinition {
    root: SmartPlaylistRuleGroup;
    limit?: number;
    sortBy: SmartPlaylistSortBy;
    sortDirection: SmartPlaylistSortDirection;
}

export interface SmartPlaylistSummaryVM {
    id: string;
    name: string;
    description?: string;
    artworkUrl?: string;
    mediaType: PlaylistMediaType;
    trackCount: number;
    createdAt: string;
    updatedAt: string;

    // Visible, read-only, to every profile on the server once shared. isOwner is
    // false for someone else's shared playlist: hide the edit controls, because
    // every edit endpoint answers 404 to anyone but the owner.
    isShared: boolean;
    isOwner: boolean;
    ownerName: string;
}

export interface SmartPlaylistDetailVM {
    id: string;
    name: string;
    description?: string;
    artworkUrl?: string;
    mediaType: PlaylistMediaType;
    definition: SmartPlaylistDefinition;
    createdAt: string;
    updatedAt: string;

    // Visible, read-only, to every profile on the server once shared. isOwner is
    // false for someone else's shared playlist: hide the edit controls, because
    // every edit endpoint answers 404 to anyone but the owner.
    isShared: boolean;
    isOwner: boolean;
    ownerName: string;
}

export interface SmartPlaylistSaveRequest {
    name: string;
    description?: string | null;
    artworkUrl?: string | null;
    mediaType: PlaylistMediaType;
    definition: SmartPlaylistDefinition;
}

export interface SmartPlaylistMovieVM {
    id: string;
    title: string;
    year?: number;
    posterUrl?: string;
    backgroundUrl?: string;
    durationSeconds?: number;
    contentRating?: string;
    isWatched: boolean;
}

export interface SmartPlaylistEpisodeVM {
    id: string;
    title: string;
    showTitle?: string;
    seasonNumber?: number;
    episodeNumber?: number;
    endEpisodeNumber?: number;
    posterUrl?: string;
    durationSeconds?: number;
    contentRating?: string;
    isWatched: boolean;
}

export interface SmartPlaylistItemsVM {
    mediaType: PlaylistMediaType;
    tracks?: ArtistTrackVM[];
    movies?: SmartPlaylistMovieVM[];
    episodes?: SmartPlaylistEpisodeVM[];
    books?: BookListItem[];
    comicIssues?: ComicIssueItem[];
}

export const emptyRuleGroup = (): SmartPlaylistRuleGroup => ({
    match: 'All',
    rules: [],
    groups: []
});

export const emptyDefinition = (): SmartPlaylistDefinition => ({
    root: emptyRuleGroup(),
    limit: 100,
    sortBy: 'Random',
    sortDirection: 'Asc'
});

export const PLAYLIST_MEDIA_TYPES: { value: PlaylistMediaType; label: string }[] = [
    { value: 'Music', label: 'Music' },
    { value: 'Movies', label: 'Movies' },
    { value: 'Shows', label: 'Shows' },
    { value: 'Mixed', label: 'Mixed' },
    { value: 'Books', label: 'Books' },
    { value: 'Audiobooks', label: 'Audiobooks' },
    { value: 'Comics', label: 'Comics' }
];

export const smartPlaylistService = {
    list: async (serverId?: string): Promise<SmartPlaylistSummaryVM[]> => {
        const response = await apiClient.get<SmartPlaylistSummaryVM[]>('/smart-playlists/', { serverId });
        return response.data;
    },

    get: async (id: string, serverId?: string): Promise<SmartPlaylistDetailVM | null> => {
        try {
            const response = await apiClient.get<SmartPlaylistDetailVM>(`/smart-playlists/${id}`, { serverId });
            return response.data;
        } catch (err: unknown) {
            const status = getResponseStatus(err);
            if (status === 404) return null;
            throw err;
        }
    },

    create: async (request: SmartPlaylistSaveRequest, serverId?: string): Promise<SmartPlaylistSummaryVM> => {
        const response = await apiClient.post<SmartPlaylistSummaryVM>('/smart-playlists/', request, { serverId });
        return response.data;
    },

    update: async (id: string, request: SmartPlaylistSaveRequest, serverId?: string): Promise<SmartPlaylistSummaryVM> => {
        const response = await apiClient.put<SmartPlaylistSummaryVM>(`/smart-playlists/${id}`, request, { serverId });
        return response.data;
    },

    remove: async (id: string, serverId?: string): Promise<void> => {
        await apiClient.delete(`/smart-playlists/${id}`, { serverId });
    },

    getItems: async (id: string, serverId?: string): Promise<SmartPlaylistItemsVM> => {
        const response = await apiClient.get<SmartPlaylistItemsVM>(`/smart-playlists/${id}/items`, { serverId });
        return response.data;
    },

    setShared: async (id: string, isShared: boolean, serverId?: string): Promise<void> => {
        await apiClient.put(`/smart-playlists/${id}/sharing`, { isShared }, { serverId });
    },
    // Copies the rules. The copy is the viewer's, runs on their own plays and
    // ratings from then on, and starts unshared.
    copy: async (id: string, serverId?: string): Promise<{ id: string }> => {
        const response = await apiClient.post<{ id: string }>(`/smart-playlists/${id}/copy`, null, { serverId });
        return response.data;
    },
    preview: async (mediaType: PlaylistMediaType, definition: SmartPlaylistDefinition, serverId?: string): Promise<number> => {
        const response = await apiClient.post<{ count: number }>('/smart-playlists/preview', { mediaType, definition }, { serverId });
        return response.data.count;
    }
};
