import { apiClient } from '../client';

export interface ProfileScheduleVM {
    dayOfWeek: number;
    startTime: string;
    endTime: string;
    // Where the block was set; its times are in the viewer's zone.
    timeZone?: string | null;
}

export interface ProfileHoursVM {
    isLimited: boolean;
    isOpen: boolean;
    opensAt?: string | null;
    closesAt?: string | null;
    message?: string | null;
    timeZone: string;
}

export interface UserProfileVM {
    id: string;
    name: string;
    isAdmin: boolean;
    profileImageUrl?: string;
    hasPin: boolean;
    allowedMovieRatings: string[];
    allowedTvRatings: string[];
    allowedMusicRatings: string[];
    allowedBookRatings?: string[];
    allowedComicRatings?: string[];
    blockUnratedContent: boolean;
    hasAllLibraryAccess: boolean;
    allowedLibraryIds: string[];
    hasAllIptvAccess: boolean;
    allowedIptvPlaylistIds: string[];
    accessSchedules: ProfileScheduleVM[];
    canRecordLiveTv: boolean;
    canAddCustomPodcastFeeds: boolean;
    lastFmUsername?: string;
    listenBrainzUsername?: string | null;
    showtimesLocation?: string | null;
    // The profile's own opt-out from AI playlists; true unless switched off.
    aiMusicPlaylistsEnabled?: boolean;
}

export interface ShowtimesLocationDto {
    location?: string | null;
}

export interface ViewingHistoryVM {
    watchedCount: number;
    inProgressCount: number;
    ratingCount: number;
}

export interface ClearViewingHistoryRequest {
    watchHistory: boolean;
    ratings: boolean;
}

export interface ClearedViewingHistoryVM {
    watchStatesRemoved: number;
    ratingsRemoved: number;
}

export type UpNextOrder = 'InOrder' | 'WhereILeftOff';

export type EpisodeLayout = 'Row' | 'List';

export interface PlaybackPreferencesVM {
    autoSkipIntro: boolean;
    autoSkipCredits: boolean;
    autoPlayNext: boolean;
    upNextOrder?: UpNextOrder;
    episodeLayout?: EpisodeLayout;
    minimumCreditsSceneSeconds: number;
}

export type LibrarySortField =
    | 'Title'
    | 'ReleaseDate'
    | 'DateAdded'
    | 'AdminRating'
    | 'MyRating'
    | 'CriticRating'
    | 'AudienceRating'
    | 'ContentRating'
    | 'Duration'
    | 'Resolution';

export interface LibrarySortVM {
    sort: LibrarySortField | null;
    descending: boolean;
}

export type SubtitleMode = 'Default' | 'Smart' | 'ForcedOnly' | 'Always' | 'Off';

export interface TrackPreferencesVM {
    audioLanguage?: string | null;
    subtitleLanguage?: string | null;
    subtitleMode?: SubtitleMode | null;
    preferHearingImpairedSubtitles: boolean;
    serverLanguage: string;
    serverSubtitleMode: SubtitleMode;
}

export interface SaveTrackPreferencesRequest {
    audioLanguage: string | null;
    subtitleLanguage: string | null;
    subtitleMode: SubtitleMode | null;
    preferHearingImpairedSubtitles: boolean;
}

export interface ReadingPreferencesVM {
    spoilerGuard: boolean;
    linkedEditionsShareMarks: boolean;
    autoPlayNextBook: boolean;
}

export interface ClientSettingsVM {
    playback: PlaybackPreferencesVM;
    tracks: TrackPreferencesVM;
    librarySort: LibrarySortVM;
    reading: ReadingPreferencesVM;
}

export interface SaveClientSettingsRequest {
    playback?: PlaybackPreferencesVM;
    tracks?: SaveTrackPreferencesRequest;
    librarySort?: LibrarySortVM;
    reading?: ReadingPreferencesVM;
}

export type ContinueWatchingTiles = 'Posters' | 'Wide';

export interface DeviceSettingsVM {
    bitrate: number;
    maxResolution: number;
    skipBackSeconds: number;
    skipForwardSeconds: number;
    volumeStepPercent: number;
    soundOnClick: boolean;
    soundOnNavOpen: boolean;
    soundOnMove: boolean;
    confirmExit: boolean;
    autoPlayTrailers: boolean;
    continueWatchingTiles: ContinueWatchingTiles;
    titleLogos: boolean;
}

export interface ProfileDeviceVM {
    deviceId: string;
    name: string;
    nickname: string;
    clientName: string;
    deviceType: string;
    operatingSystem: string;
    lastConnectedAt?: string | null;
    settings: DeviceSettingsVM;
}

export interface SaveProfileDeviceSettingsRequest {
    deviceIds?: string[] | null;
    settings: DeviceSettingsVM;
}

export const profileService = {
    // Account owner only. Off means nothing about this profile's listening is
    // sent to OpenAI, and no one can Blend with it.
    setAiPlaylistsEnabled: async (profileId: string, enabled: boolean, serverId?: string): Promise<void> => {
        await apiClient.put(`/users/profiles/${profileId}/ai-playlists`, { enabled }, { serverId });
    },
    createProfile: async (userId: string, name: string, profileImageUrl?: string, pin?: string, allowedMovieRatings: string[] = [], allowedTvRatings: string[] = [], allowedMusicRatings: string[] = [], hasAllLibraryAccess = true, blockUnrated = false, allowedLibs: string[] = [], hasAllIptv = true, allowedIptv: string[] = [], schedules: ProfileScheduleVM[] = [], canRecordLiveTv = false, canAddCustomPodcastFeeds = true, serverId?: string, showtimesLocation: string | null = null, allowedBookRatings?: string[], allowedComicRatings?: string[]): Promise<void> => {
        await apiClient.post(`/users/${userId}/profiles`, {
            name, profileImageUrl, pin,
            allowedMovieRatings, allowedTvRatings, allowedMusicRatings, allowedBookRatings, allowedComicRatings,
            hasAllLibraryAccess,
            blockUnratedContent: blockUnrated, allowedLibraryIds: allowedLibs,
            hasAllIptvAccess: hasAllIptv, allowedIptvPlaylistIds: allowedIptv,
            accessSchedules: schedules, canRecordLiveTv, canAddCustomPodcastFeeds,
            showtimesLocation
        }, { serverId });
    },

    updateProfile: async (profileId: string, name: string, profileImageUrl?: string, pin?: string | null, allowedMovieRatings: string[] = [], allowedTvRatings: string[] = [], allowedMusicRatings: string[] = [], hasAllLibraryAccess = true, blockUnrated = false, allowedLibs: string[] = [], hasAllIptv = true, allowedIptv: string[] = [], schedules: ProfileScheduleVM[] = [], canRecordLiveTv = false, canAddCustomPodcastFeeds = true, serverId?: string, showtimesLocation: string | null = null, allowedBookRatings?: string[], allowedComicRatings?: string[]): Promise<void> => {
        await apiClient.put(`/users/profiles/${profileId}`, {
            name, profileImageUrl, pin,
            allowedMovieRatings, allowedTvRatings, allowedMusicRatings, allowedBookRatings, allowedComicRatings,
            hasAllLibraryAccess,
            blockUnratedContent: blockUnrated, allowedLibraryIds: allowedLibs,
            hasAllIptvAccess: hasAllIptv, allowedIptvPlaylistIds: allowedIptv,
            accessSchedules: schedules, canRecordLiveTv, canAddCustomPodcastFeeds,
            showtimesLocation
        }, { serverId });
    },

    deleteProfile: async (profileId: string, serverId?: string): Promise<void> => {
        await apiClient.delete(`/users/profiles/${profileId}`, { serverId });
    },

    getMyShowtimesLocation: async (serverId?: string): Promise<ShowtimesLocationDto> => {
        const response = await apiClient.get<ShowtimesLocationDto>('/users/profiles/me/showtimes-location', { serverId });
        return response.data;
    },

    getMyAccessHours: async (serverId?: string): Promise<ProfileHoursVM> => {
        const response = await apiClient.get<ProfileHoursVM>('/users/profiles/me/access-hours', { serverId });
        return response.data;
    },

    saveMyShowtimesLocation: async (location: string | null, serverId?: string): Promise<ShowtimesLocationDto> => {
        const response = await apiClient.put<ShowtimesLocationDto, ShowtimesLocationDto>(
            '/users/profiles/me/showtimes-location',
            { location },
            { serverId }
        );
        return response.data;
    },

    adminSetShowtimesLocation: async (profileId: string, location: string | null, serverId?: string): Promise<ShowtimesLocationDto> => {
        const response = await apiClient.put<ShowtimesLocationDto, ShowtimesLocationDto>(
            `/users/profiles/${profileId}/showtimes-location`,
            { location },
            { serverId }
        );
        return response.data;
    },

    adminGetViewingHistory: async (profileId: string, serverId?: string): Promise<ViewingHistoryVM> => {
        const response = await apiClient.get<ViewingHistoryVM>(`/users/profiles/${profileId}/viewing-history`, { serverId });
        return response.data;
    },

    adminClearViewingHistory: async (profileId: string, request: ClearViewingHistoryRequest, serverId?: string): Promise<ClearedViewingHistoryVM> => {
        const response = await apiClient.post<ClearedViewingHistoryVM>(`/users/profiles/${profileId}/viewing-history/clear`, request, { serverId });
        return response.data;
    },

    adminGetClientSettings: async (profileId: string, serverId?: string): Promise<ClientSettingsVM> => {
        const response = await apiClient.get<ClientSettingsVM>(`/users/profiles/${profileId}/client-settings`, { serverId });
        return response.data;
    },

    adminSaveClientSettings: async (profileId: string, request: SaveClientSettingsRequest, serverId?: string): Promise<ClientSettingsVM> => {
        const response = await apiClient.put<ClientSettingsVM, SaveClientSettingsRequest>(`/users/profiles/${profileId}/client-settings`, request, { serverId });
        return response.data;
    },

    adminGetDeviceSettings: async (profileId: string, serverId?: string): Promise<ProfileDeviceVM[]> => {
        const response = await apiClient.get<ProfileDeviceVM[]>(`/users/profiles/${profileId}/device-settings`, { serverId });
        return response.data.map(device => ({ ...device, nickname: device.nickname ?? '' }));
    },

    adminSaveDeviceSettings: async (profileId: string, request: SaveProfileDeviceSettingsRequest, serverId?: string): Promise<ProfileDeviceVM[]> => {
        const response = await apiClient.put<ProfileDeviceVM[], SaveProfileDeviceSettingsRequest>(`/users/profiles/${profileId}/device-settings`, request, { serverId });
        return response.data.map(device => ({ ...device, nickname: device.nickname ?? '' }));
    },

    getMyPlaybackPreferences: async (serverId?: string): Promise<PlaybackPreferencesVM> => {
        const response = await apiClient.get<PlaybackPreferencesVM>('/users/profiles/me/playback-preferences', { serverId });
        return response.data;
    },

    saveMyPlaybackPreferences: async (prefs: PlaybackPreferencesVM, serverId?: string): Promise<PlaybackPreferencesVM> => {
        const response = await apiClient.put<PlaybackPreferencesVM, PlaybackPreferencesVM>(
            '/users/profiles/me/playback-preferences',
            prefs,
            { serverId }
        );
        return response.data;
    },

    getMyReadingPreferences: async (serverId?: string): Promise<ReadingPreferencesVM> =>
        (await apiClient.get<ReadingPreferencesVM>('/users/profiles/me/reading-preferences', { serverId })).data,

    saveMyReadingPreferences: async (preferences: ReadingPreferencesVM, serverId?: string): Promise<ReadingPreferencesVM> =>
        (await apiClient.put<ReadingPreferencesVM, ReadingPreferencesVM>('/users/profiles/me/reading-preferences', preferences, { serverId })).data,

    getMyLibrarySort: async (serverId?: string): Promise<LibrarySortVM> => {
        const response = await apiClient.get<LibrarySortVM>('/users/profiles/me/library-sort', { serverId });
        return response.data;
    },

    saveMyLibrarySort: async (sort: LibrarySortVM, serverId?: string): Promise<LibrarySortVM> => {
        const response = await apiClient.put<LibrarySortVM, LibrarySortVM>('/users/profiles/me/library-sort', sort, { serverId });
        return response.data;
    },

    getMyTrackPreferences: async (serverId?: string): Promise<TrackPreferencesVM> => {
        const response = await apiClient.get<TrackPreferencesVM>('/users/profiles/me/track-preferences', { serverId });
        return response.data;
    },

    saveMyTrackPreferences: async (prefs: SaveTrackPreferencesRequest, serverId?: string): Promise<TrackPreferencesVM> => {
        const response = await apiClient.put<TrackPreferencesVM, SaveTrackPreferencesRequest>(
            '/users/profiles/me/track-preferences',
            prefs,
            { serverId }
        );
        return response.data;
    }
};
