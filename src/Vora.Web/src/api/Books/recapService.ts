import { apiClient } from '../client';

export type RecapState = 'None' | 'Making' | 'Ready' | 'Failed';

export interface BookRecap {
    isAvailable: boolean;
    isOn: boolean;
    isSentToOpenAi: boolean;
    state: RecapState;
    done: number;
    readTo: number;
    hasReadOn: boolean;
    problem?: string | null;
    recap: string[];
    people: { name: string; about: string }[];
}

export const recapService = {
    get: async (bookId: string, serverId?: string): Promise<BookRecap> =>
        (await apiClient.get<BookRecap>(`/books/${bookId}/recap`, { serverId })).data,
    make: async (bookId: string, serverId?: string): Promise<BookRecap> =>
        (await apiClient.post<BookRecap>(`/books/${bookId}/recap`, null, { serverId })).data,
    setOn: async (isOn: boolean, serverId?: string): Promise<void> => {
        await apiClient.put('/books/recaps', { isOn }, { serverId });
    },
};
