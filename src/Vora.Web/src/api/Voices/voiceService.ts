import { apiClient } from '../client';
import { serverAddress } from '../../utils/serverAddress';

export interface VoraVoice {
    id: string;
    name: string;
    language: string;
}

export interface VoraVoiceList {
    areReady: boolean;
    defaultVoice: string;
    voices: VoraVoice[];
    inUse?: VoiceChoices;
}

export interface VoiceChoices {
    ebook?: string | null;
    comic?: string | null;
    comicNarrator?: string | null;
    /** A profile's only. Left out of a save, it stays as it is. */
    speed?: number | null;
}

export interface VoiceChoicesView {
    chosen: VoiceChoices;
    otherwise: VoiceChoices;
}

export type VoiceOwner = 'mine' | 'defaults' | `profiles/${string}`;

export interface SpokenWord {
    start: number;
    length: number;
    from: number;
    to: number;
}

export interface SpokenClip {
    url: string;
    seconds: number;
    words: SpokenWord[];
    expiresAt: string;
}

export const voiceService = {
    list: async (serverId?: string): Promise<VoraVoiceList> => (await apiClient.get<VoraVoiceList>('/voices', { serverId })).data,

    getChoices: async (owner: VoiceOwner, serverId?: string): Promise<VoiceChoicesView> => (await apiClient.get<VoiceChoicesView>(`/voices/${owner}`, { serverId })).data,

    saveChoices: async (owner: VoiceOwner, choices: VoiceChoices, serverId?: string): Promise<VoiceChoicesView> => (await apiClient.put<VoiceChoicesView>(`/voices/${owner}`, choices, { serverId })).data,

    speak: async (text: string, voice: string, serverId?: string): Promise<SpokenClip> => {
        const clip = (await apiClient.post<SpokenClip>('/voices/speech', { text, voice }, { serverId })).data;
        return { ...clip, url: serverAddress(clip.url, serverId) };
    },
};
