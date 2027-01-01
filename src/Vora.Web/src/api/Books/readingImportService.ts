import { apiClient } from '../client';

export type ReadingImportSource = 'Goodreads' | 'StoryGraph' | 'Calibre';

export interface ReadingServer {
    id: string;
    name: string;
    whereToFindTheKey: string;
}

export interface ServerImportRequest {
    key: string;
    replaceRatings: boolean;
    readAgain?: boolean;
}

export type ImportedShelf = 'Other' | 'ToRead' | 'Reading' | 'Read' | 'NotFinished';

export interface MissingBook {
    title: string;
    author?: string | null;
    shelf: ImportedShelf;
}

export interface ReadingImport {
    source?: ReadingImportSource | null;
    serverName?: string | null;
    isSaved: boolean;
    books: number;
    comics: number;
    inLibrary: number;
    notInLibrary: number;
    newlyRead: number;
    alreadyRead: number;
    datesAdded: number;
    started: number;
    placesAdded: number;
    ratingsAdded: number;
    ratingsKept: number;
    wantToRead: number;
    wantToReadAdded: number;
    missing: MissingBook[];
}

const send = (path: string) => async (file: File, replaceRatings: boolean, serverId?: string): Promise<ReadingImport> => {
    const data = new FormData();
    data.append('file', file);
    return (await apiClient.post<ReadingImport>(path, data, { params: { replaceRatings }, headers: { 'Content-Type': 'multipart/form-data' }, serverId })).data;
};

export const readingImportService = {
    preview: send('/books/import/preview'),
    save: send('/books/import'),
    getServers: async (serverId?: string): Promise<ReadingServer[]> => (await apiClient.get<ReadingServer[]>('/books/import/servers', { serverId })).data,
    previewServer: async (id: string, request: ServerImportRequest, serverId?: string): Promise<ReadingImport> =>
        (await apiClient.post<ReadingImport>(`/books/import/servers/${encodeURIComponent(id)}/preview`, request, { serverId })).data,
    saveServer: async (id: string, request: ServerImportRequest, serverId?: string): Promise<ReadingImport> =>
        (await apiClient.post<ReadingImport>(`/books/import/servers/${encodeURIComponent(id)}`, request, { serverId })).data,
};
