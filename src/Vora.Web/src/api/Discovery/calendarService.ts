import { apiClient } from '../client';

export interface CalendarEventVM {
    id: string;
    externalId?: string;
    externalProviderId?: string;
    libraryItemId?: string;
    bookSeriesId?: string;
    title: string;
    subTitle?: string;
    mediaType: string;
    releaseDate: string;
    airTime?: string;
    releaseType: string;
    contentRating: string;
    posterUrl?: string;
    backgroundUrl?: string;
    isInLibrary: boolean;
    isWatchlisted: boolean;
    // On this profile's watchlist, a favorite series or author, or a show or series it is part way through.
    isFollowed?: boolean;
}

export const calendarService = {
    getEvents: async (startDate: Date, endDate: Date, serverId?: string): Promise<CalendarEventVM[]> => {
        const response = await apiClient.get<CalendarEventVM[]>('/calendar', {
            params: {
                startDate: startDate.toISOString(),
                endDate: endDate.toISOString()
            },
            serverId
        });
        return response.data;
    }
};