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
}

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

    speak: async (text: string, voice: string, serverId?: string): Promise<SpokenClip> => {
        const clip = (await apiClient.post<SpokenClip>('/voices/speech', { text, voice }, { serverId })).data;
        return { ...clip, url: serverAddress(clip.url, serverId) };
    },
};
