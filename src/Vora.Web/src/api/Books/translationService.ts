import { apiClient } from '../client';

export interface TranslationOptions {
    isAvailable: boolean;
    isSentToOpenAi: boolean;
    longestText: number;
    languages: { code: string; name: string }[];
}

export const canTranslate = (text: string, longest: number): boolean => /\p{L}/u.test(text) && text.trim().length <= longest;

export const translationService = {
    getOptions: async (serverId?: string): Promise<TranslationOptions> =>
        (await apiClient.get<TranslationOptions>('/books/translation', { serverId })).data,
    translate: async (bookId: string, text: string, to: string, serverId?: string): Promise<string> =>
        (await apiClient.post<{ text: string }>(`/books/${bookId}/translation`, { text, to }, { serverId })).data.text,
};
