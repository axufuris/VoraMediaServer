import { apiClient } from '../client';
import type { ComicDirection } from '../Comics/comicService';

export type EditedKind = 'book' | 'comicSeries' | 'comicIssue';
export type NamedKind = 'bookSeries' | 'person' | 'comicSeries';

interface SharedEdits {
    title: string;
    sortTitle?: string | null;
    overview?: string | null;
    publisher?: string | null;
    releaseDate?: string | null;
    ageRating?: string | null;
    coverUrl?: string | null;
    lockedFields: string[];
}

export interface ReadingEdits extends SharedEdits {
    subtitle?: string | null;
    authors?: string[];
    narrators?: string[];
    seriesName?: string | null;
    seriesPosition?: number | null;
    language?: string | null;
    genres?: string[];
    storyTitle?: string | null;
    direction?: ComicDirection | null;
    credits?: { role: string; names: string[] }[];
}

export interface KnownNames {
    id: string;
    name: string;
    otherNames: { id: string; name: string }[];
}

const EDITED_PATHS: Record<EditedKind, string> = { book: '/books', comicSeries: '/comics/series', comicIssue: '/comics/issues' };
const NAMED_PATHS: Record<NamedKind, string> = { bookSeries: '/books/series', person: '/books/people', comicSeries: '/comics/series' };

export const readingEditService = {
    getEdits: async (kind: EditedKind, id: string, serverId?: string): Promise<ReadingEdits> =>
        (await apiClient.get<ReadingEdits>(`${EDITED_PATHS[kind]}/${id}/edits`, { serverId })).data,

    saveEdits: async (kind: EditedKind, id: string, edits: ReadingEdits, serverId?: string): Promise<void> => {
        await apiClient.put(`${EDITED_PATHS[kind]}/${id}/edits`, edits, { serverId });
    },

    getNames: async (kind: NamedKind, id: string, serverId?: string): Promise<KnownNames> =>
        (await apiClient.get<KnownNames>(`${NAMED_PATHS[kind]}/${id}/names`, { serverId })).data,

    rename: async (kind: NamedKind, id: string, name: string, serverId?: string): Promise<void> => {
        await apiClient.put(`${NAMED_PATHS[kind]}/${id}/name`, { name }, { serverId });
    },

    merge: async (kind: NamedKind, keptId: string, mergedId: string, serverId?: string): Promise<void> => {
        await apiClient.post(`${NAMED_PATHS[kind]}/${keptId}/merge`, { mergedId }, { serverId });
    },

    addPersonName: async (personId: string, name: string, serverId?: string): Promise<void> => {
        await apiClient.post(`${NAMED_PATHS.person}/${personId}/names`, { name }, { serverId });
    },

    forgetName: async (kind: NamedKind, id: string, nameId: string, serverId?: string): Promise<void> => {
        await apiClient.delete(`${NAMED_PATHS[kind]}/${id}/names/${nameId}`, { serverId });
    },
};
