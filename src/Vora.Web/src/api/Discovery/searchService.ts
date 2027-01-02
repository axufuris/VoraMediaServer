import { apiClient } from '../client';
import { serverVault } from '../../utils/serverVault';
import type { BookListItem } from '../Books/bookService';
import type { IptvChannelVM } from '../Iptv/iptvAdminService';
import type { IptvProgramDto } from '../Iptv/iptvClientService';
import type { VideoPerson } from '../Media/videoPeopleService';
import { liveTvResultKey } from '../../utils/liveTvSearchLabels';

export interface MediaSearchResult {
    id: string;
    type: string;
    title: string;
    sortTitle?: string;
    contentRating?: string;
    posterUrl?: string;
    backgroundUrl?: string;
    releaseDate?: string;
}

export interface ActorSearchResult {
    id: string;
    name: string;
    profileImageUrl?: string;
}

export interface CollectionSearchResult {
    id: string;
    title: string;
    posterUrl?: string;
}

export interface MusicSearchResult {
    id: string;
    type: 'Artist' | 'Album' | 'Track';
    title: string;
    subtitle?: string;
    artworkUrl?: string;
    artistId?: string;
    albumId?: string;
}

export interface BookPersonSearchResult {
    id: string;
    name: string;
    imageUrl?: string | null;
    roles: string[];
    libraryId: string;
    libraryType: string;
    titles: number;
}

export interface ComicSearchResult {
    id: string;
    kind: 'Series' | 'Issue';
    seriesId: string;
    title: string;
    storyTitle?: string | null;
    coverUrl?: string | null;
    year?: number | null;
    publisher?: string | null;
    issues: number;
    unread: number;
    progress: number;
    isFinished: boolean;
    hidesSpoilers?: boolean;
}

export interface LiveTvSearchResult {
    channel: IptvChannelVM;
    program?: IptvProgramDto | null;
    isLive: boolean;
    match: 'Channel' | 'Program';
    recordingScheduled: boolean;
    reminderId?: string | null;
}

export interface GlobalSearchResponse {
    query: string;
    movies: MediaSearchResult[];
    tvShows: MediaSearchResult[];
    actors: ActorSearchResult[];
    collections: CollectionSearchResult[];
    music: MusicSearchResult[];
    liveTv?: LiveTvSearchResult[];
    books?: BookListItem[];
    audiobooks?: BookListItem[];
    comics?: ComicSearchResult[];
    bookPeople?: BookPersonSearchResult[];
    people?: VideoPerson[];
}

export interface ServerOrigin {
    serverId: string;
    serverName: string;
}

export type TaggedMediaSearchResult = MediaSearchResult & ServerOrigin;
export type TaggedActorSearchResult = ActorSearchResult & ServerOrigin;
export type TaggedCollectionSearchResult = CollectionSearchResult & ServerOrigin;
export type TaggedMusicSearchResult = MusicSearchResult & ServerOrigin;
export type TaggedBookSearchResult = BookListItem & ServerOrigin;
export type TaggedComicSearchResult = ComicSearchResult & ServerOrigin;
export type TaggedBookPersonSearchResult = BookPersonSearchResult & ServerOrigin;
export type TaggedVideoPersonSearchResult = VideoPerson & ServerOrigin;
export type TaggedLiveTvSearchResult = LiveTvSearchResult & ServerOrigin;

export interface AggregatedGlobalSearchResponse {
    query: string;
    movies: TaggedMediaSearchResult[];
    tvShows: TaggedMediaSearchResult[];
    actors: TaggedActorSearchResult[];
    collections: TaggedCollectionSearchResult[];
    music: TaggedMusicSearchResult[];
    liveTv: TaggedLiveTvSearchResult[];
    books: TaggedBookSearchResult[];
    audiobooks: TaggedBookSearchResult[];
    comics: TaggedComicSearchResult[];
    bookPeople: TaggedBookPersonSearchResult[];
    videoPeople: TaggedVideoPersonSearchResult[];
    failedServerIds: string[];
    serverCount: number;
}

export const searchService = {
    searchAll: async (query: string, serverId?: string): Promise<GlobalSearchResponse> => {
        const response = await apiClient.get<GlobalSearchResponse>(`/search?q=${encodeURIComponent(query)}`, { serverId });
        return response.data;
    },

    searchLiveTv: async (query: string, origin: ServerOrigin, signal?: AbortSignal): Promise<TaggedLiveTvSearchResult[]> => {
        const response = await apiClient.get<LiveTvSearchResult[]>(`/search/live-tv?q=${encodeURIComponent(query)}`, { serverId: origin.serverId, signal });
        return response.data.map(r => ({ ...r, ...origin }));
    },

    searchAllServers: async (query: string): Promise<AggregatedGlobalSearchResponse> => {
        const servers = serverVault.getServers();
        if (servers.length === 0) {
            return { query, movies: [], tvShows: [], actors: [], collections: [], music: [], liveTv: [], books: [], audiobooks: [], comics: [], bookPeople: [], videoPeople: [], failedServerIds: [], serverCount: 0 };
        }

        const probes = await Promise.allSettled(
            servers.map(s => apiClient.get<GlobalSearchResponse>(`/search?q=${encodeURIComponent(query)}`, { serverId: s.id }).then(r => ({ server: s, data: r.data })))
        );

        const movies: TaggedMediaSearchResult[] = [];
        const tvShows: TaggedMediaSearchResult[] = [];
        const actors: TaggedActorSearchResult[] = [];
        const collections: TaggedCollectionSearchResult[] = [];
        const music: TaggedMusicSearchResult[] = [];
        const liveTv: TaggedLiveTvSearchResult[] = [];
        const books: TaggedBookSearchResult[] = [];
        const audiobooks: TaggedBookSearchResult[] = [];
        const comics: TaggedComicSearchResult[] = [];
        const bookPeople: TaggedBookPersonSearchResult[] = [];
        const videoPeople: TaggedVideoPersonSearchResult[] = [];
        const failedServerIds: string[] = [];

        const seenMovie = new Set<string>();
        const seenTvShow = new Set<string>();
        const seenActor = new Set<string>();
        const seenCollection = new Set<string>();
        const seenMusic = new Set<string>();
        const seenLiveTv = new Set<string>();

        for (let i = 0; i < probes.length; i++) {
            const probe = probes[i];
            const server = servers[i];
            if (probe.status === 'rejected') {
                failedServerIds.push(server.id);
                continue;
            }
            const origin: ServerOrigin = { serverId: server.id, serverName: server.name };
            const data = probe.value.data;

            for (const m of data.movies) {
                const key = `${server.id}-${m.id}`;
                if (seenMovie.has(key)) continue;
                seenMovie.add(key);
                movies.push({ ...m, ...origin });
            }
            for (const s of data.tvShows) {
                const key = `${server.id}-${s.id}`;
                if (seenTvShow.has(key)) continue;
                seenTvShow.add(key);
                tvShows.push({ ...s, ...origin });
            }
            for (const a of data.actors) {
                const key = `${server.id}-${a.id}`;
                if (seenActor.has(key)) continue;
                seenActor.add(key);
                actors.push({ ...a, ...origin });
            }
            for (const c of data.collections) {
                const key = `${server.id}-${c.id}`;
                if (seenCollection.has(key)) continue;
                seenCollection.add(key);
                collections.push({ ...c, ...origin });
            }
            if (data.music) {
                for (const m of data.music) {
                    const key = `${server.id}-${m.type}-${m.id}`;
                    if (seenMusic.has(key)) continue;
                    seenMusic.add(key);
                    music.push({ ...m, ...origin });
                }
            }
            books.push(...(data.books ?? []).map(book => ({ ...book, ...origin })));
            audiobooks.push(...(data.audiobooks ?? []).map(book => ({ ...book, ...origin })));
            comics.push(...(data.comics ?? []).map(comic => ({ ...comic, ...origin })));
            bookPeople.push(...(data.bookPeople ?? []).map(person => ({ ...person, ...origin })));
            videoPeople.push(...(data.people ?? []).map(person => ({ ...person, ...origin })));
            for (const r of data.liveTv ?? []) {
                const tagged = { ...r, ...origin };
                const key = liveTvResultKey(tagged);
                if (seenLiveTv.has(key)) continue;
                seenLiveTv.add(key);
                liveTv.push(tagged);
            }
        }

        return { query, movies, tvShows, actors, collections, music, liveTv, books, audiobooks, comics, bookPeople, videoPeople, failedServerIds, serverCount: servers.length };
    }
};
