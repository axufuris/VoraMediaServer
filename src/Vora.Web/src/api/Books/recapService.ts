import { apiClient } from '../client';

export type RecapState = 'None' | 'Making' | 'Ready' | 'Failed';

export interface WrittenFromBook {
    isAvailable: boolean;
    isOn: boolean;
    isSentToOpenAi: boolean;
    state: RecapState;
    done: number;
    readTo: number;
    hasReadOn: boolean;
    problem?: string | null;
}

export interface BookRecap extends WrittenFromBook {
    recap: string[];
    people: { name: string; about: string }[];
}

export interface BookCharacter {
    name: string;
    alsoCalled: string[];
    about: string;
    firstSeen?: string | null;
}

export interface BookCharacters extends WrittenFromBook {
    characters: BookCharacter[];
}

export const recapService = {
    get: async (bookId: string, serverId?: string): Promise<BookRecap> =>
        (await apiClient.get<BookRecap>(`/books/${bookId}/recap`, { serverId })).data,
    make: async (bookId: string, serverId?: string): Promise<BookRecap> =>
        (await apiClient.post<BookRecap>(`/books/${bookId}/recap`, null, { serverId })).data,
    getCharacters: async (bookId: string, serverId?: string): Promise<BookCharacters> =>
        (await apiClient.get<BookCharacters>(`/books/${bookId}/characters`, { serverId })).data,
    makeCharacters: async (bookId: string, serverId?: string): Promise<BookCharacters> =>
        (await apiClient.post<BookCharacters>(`/books/${bookId}/characters`, null, { serverId })).data,
    setOn: async (isOn: boolean, serverId?: string): Promise<void> => {
        await apiClient.put('/books/recaps', { isOn }, { serverId });
    },
};
