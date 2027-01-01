import { apiClient } from '../client';

export interface DictionaryMeaning {
    word: string;
    language?: string | null;
    partOfSpeech?: string | null;
    definitions: { text: string; example?: string | null }[];
}

export interface DictionaryEntry {
    word: string;
    url?: string | null;
    creditText: string;
    creditUrl: string;
    meanings: DictionaryMeaning[];
}

const MOST_WORDS = 4;
const MOST_CHARACTERS = 60;

export const canLookUp = (text: string): boolean => {
    const words = text.trim();
    return /[\p{L}\p{N}]/u.test(words) && words.length <= MOST_CHARACTERS && words.split(/\s+/).length <= MOST_WORDS;
};

export const dictionaryService = {
    lookUp: async (word: string, language?: string, serverId?: string): Promise<DictionaryEntry> =>
        (await apiClient.get<DictionaryEntry>('/dictionary', { params: { word, language }, serverId })).data,
};
