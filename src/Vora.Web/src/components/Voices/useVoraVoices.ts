import { useEffect, useMemo, useState } from 'react';
import { voiceService, type SpokenClip, type VoraVoiceList } from '../../api/Voices/voiceService';

export interface VoraVoices {
    list: VoraVoiceList;
    ask: (text: string, voice: string) => Promise<SpokenClip>;
}

const MOST_KEPT = 40;

export function useVoraVoices(serverId?: string): VoraVoices | undefined {
    const [found, setFound] = useState<{ serverId?: string; list: VoraVoiceList } | null>(null);

    useEffect(() => {
        let live = true;
        voiceService.list(serverId)
            .then(list => { if (live) setFound({ serverId, list }); })
            .catch(error => console.warn('Failed to read the voices', error));
        return () => { live = false; };
    }, [serverId]);

    return useMemo(() => {
        if (!found?.list.areReady || found.serverId !== serverId) return undefined;
        const asked = new Map<string, Promise<SpokenClip>>();
        return {
            list: found.list,
            ask: (text, voice) => {
                const key = `${voice}|${text}`;
                const known = asked.get(key);
                if (known) return known;
                const clip = voiceService.speak(text, voice, serverId);
                asked.set(key, clip);
                clip.catch(() => asked.delete(key));
                if (asked.size > MOST_KEPT) asked.delete([...asked.keys()][0]);
                return clip;
            },
        };
    }, [found, serverId]);
}
