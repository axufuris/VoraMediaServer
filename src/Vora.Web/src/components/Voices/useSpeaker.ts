import { useEffect, useMemo } from 'react';
import { hasDeviceVoice, speak as speakOnDevice, stopSpeaking, type Utterance } from './deviceVoice';
import { forDeviceVoice } from './spokenMarks';
import type { VoraVoices } from './useVoraVoices';

export const VORA_VOICE = 'vora:';
export const DEVICE_VOICE = 'device';

export interface Speaker {
    speak: (utterance: Utterance) => Promise<void>;
    prepare: (utterance: Utterance) => Promise<void>;
    stop: () => void;
}

function voraVoiceFor({ voice, language, isNarrator }: Omit<Utterance, 'text' | 'speed'>, vora?: VoraVoices): string | null {
    if (!vora || language) return null;
    const known = (id: string) => vora.list.voices.some(each => each.id === id);
    if (voice.startsWith(VORA_VOICE)) return known(voice.slice(VORA_VOICE.length)) ? voice.slice(VORA_VOICE.length) : vora.list.defaultVoice;
    if (voice !== '') return null;
    const inUse = isNarrator ? vora.list.inUse?.comicNarrator : vora.list.inUse?.comic;
    return inUse && known(inUse) ? inUse : vora.list.defaultVoice;
}

export function voiceNameFor(utterance: Omit<Utterance, 'text' | 'speed'>, vora?: VoraVoices): string {
    const voice = voraVoiceFor(utterance, vora);
    return vora?.list.voices.find(each => each.id === voice)?.name ?? "the device's voice";
}

export function useSpeaker(vora?: VoraVoices): Speaker {
    const speaker = useMemo<Speaker>(() => {
        const audio = typeof Audio === 'undefined' ? null : new Audio();
        let turn = 0;
        let finish: (() => void) | null = null;

        const play = (url: string, speed: number) => new Promise<void>((resolve, reject) => {
            if (!audio) {
                reject(new Error('This browser cannot play sound.'));
                return;
            }
            finish = resolve;
            audio.onended = () => resolve();
            audio.onerror = () => reject(new Error('The clip could not be played.'));
            audio.src = url;
            audio.playbackRate = speed;
            audio.play().catch(reject);
        });

        return {
            speak: async utterance => {
                const mine = ++turn;
                if (!forDeviceVoice(utterance.text)) return;
                const voice = voraVoiceFor(utterance, vora);
                if (!vora || !voice) return speakOnDevice(utterance);
                try {
                    const clip = await vora.ask(utterance.text, voice);
                    if (mine === turn) await play(clip.url, utterance.speed);
                } catch (error) {
                    if (mine !== turn) return;
                    if (!hasDeviceVoice()) throw error;
                    console.warn('Failed to use Vora\'s voice', error);
                    await speakOnDevice({ ...utterance, voice: '' });
                }
            },
            prepare: async utterance => {
                const voice = voraVoiceFor(utterance, vora);
                if (vora && voice) await vora.ask(utterance.text, voice).catch(() => undefined);
            },
            stop: () => {
                turn++;
                audio?.pause();
                finish?.();
                finish = null;
                stopSpeaking();
            },
        };
    }, [vora]);

    useEffect(() => () => speaker.stop(), [speaker]);
    return speaker;
}
