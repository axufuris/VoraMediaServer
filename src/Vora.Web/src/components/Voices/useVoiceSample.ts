import { useCallback, useEffect, useRef, useState } from 'react';
import { voiceService, type VoraVoice } from '../../api/Voices/voiceService';

/** Every app says the same, so that the server makes each sample only once. */
export const sampleText = (voice: VoraVoice): string => `Hello, I'm ${voice.name}. This is how I sound when I read to you.`;

export interface VoiceSample {
    /** Whose sample is playing, or being made. */
    playing: string | null;
    play: (owner: string, voice: VoraVoice, speed: number) => Promise<void>;
    stop: () => void;
}

/** One sample at a time. `play` throws when it can't be heard. */
export function useVoiceSample(serverId?: string): VoiceSample {
    const [playing, setPlaying] = useState<string | null>(null);
    const audio = useRef<HTMLAudioElement | null>(null);
    const turn = useRef(0);

    const stop = useCallback(() => {
        turn.current++;
        audio.current?.pause();
        setPlaying(null);
    }, []);

    const play = useCallback(async (owner: string, voice: VoraVoice, speed: number) => {
        stop();
        const mine = turn.current;
        setPlaying(owner);
        try {
            const clip = await voiceService.speak(sampleText(voice), voice.id, serverId);
            if (mine !== turn.current) return;
            const sound = audio.current ??= new Audio();
            sound.onended = stop;
            sound.src = clip.url;
            sound.playbackRate = speed;
            await sound.play();
        } catch (error) {
            if (mine !== turn.current) return;
            stop();
            throw error;
        }
    }, [serverId, stop]);

    useEffect(() => () => {
        turn.current++;
        audio.current?.pause();
    }, []);

    return { playing, play, stop };
}
