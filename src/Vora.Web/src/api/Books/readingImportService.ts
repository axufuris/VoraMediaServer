import { apiClient } from '../client';

export type ReadingImportSource = 'Goodreads' | 'StoryGraph';
export type ImportedShelf = 'Other' | 'ToRead' | 'Reading' | 'Read' | 'NotFinished';

export interface MissingBook {
    title: string;
    author?: string | null;
    shelf: ImportedShelf;
}

export interface ReadingImport {
    source: ReadingImportSource;
    isSaved: boolean;
    books: number;
    inLibrary: number;
    notInLibrary: number;
    newlyRead: number;
    alreadyRead: number;
    datesAdded: number;
    started: number;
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
};
