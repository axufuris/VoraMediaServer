import { useSyncExternalStore } from 'react';
import { forDeviceVoice } from './spokenMarks';

export interface Utterance {
    text: string;
    voice: string;
    language?: string;
    speed: number;
    isNarrator: boolean;
}

const NARRATOR_PITCH = 0.85;
const LONGEST_PER_LETTER_MS = 250;
const SPARE_MS = 10_000;
const NO_VOICES: SpeechSynthesisVoice[] = [];

let voices: SpeechSynthesisVoice[] = NO_VOICES;

export const hasDeviceVoice = () => 'speechSynthesis' in window && 'SpeechSynthesisUtterance' in window;

function readVoices() {
    const now = window.speechSynthesis.getVoices();
    if (now.map(voice => voice.voiceURI).join() !== voices.map(voice => voice.voiceURI).join()) voices = now;
    return voices;
}

function onVoices(changed: () => void) {
    if (!hasDeviceVoice()) return () => undefined;
    window.speechSynthesis.addEventListener?.('voiceschanged', changed);
    return () => window.speechSynthesis.removeEventListener?.('voiceschanged', changed);
}

export function useDeviceVoices(): SpeechSynthesisVoice[] {
    return useSyncExternalStore(onVoices, () => hasDeviceVoice() ? readVoices() : NO_VOICES);
}

export function stopSpeaking() {
    if (hasDeviceVoice()) window.speechSynthesis.cancel();
}

export function speak({ text, voice, language, speed, isNarrator }: Utterance): Promise<void> {
    const words = forDeviceVoice(text);
    if (!words) return Promise.resolve();
    return new Promise((resolve, reject) => {
        const utterance = new SpeechSynthesisUtterance(words);
        const picked = readVoices().find(each => each.voiceURI === voice && (!language || each.lang.toLowerCase().startsWith(language)));
        if (picked) utterance.voice = picked;
        const spoken = picked?.lang ?? language;
        if (spoken) utterance.lang = spoken;
        utterance.rate = speed;
        utterance.pitch = isNarrator && !picked ? NARRATOR_PITCH : 1;
        const guard = window.setTimeout(() => {
            stopSpeaking();
            resolve();
        }, SPARE_MS + text.length * LONGEST_PER_LETTER_MS / speed);
        utterance.onend = () => {
            window.clearTimeout(guard);
            resolve();
        };
        utterance.onerror = ({ error }) => {
            window.clearTimeout(guard);
            if (error === 'canceled' || error === 'interrupted') resolve();
            else reject(new Error(`The device could not speak: ${error}`));
        };
        window.speechSynthesis.speak(utterance);
    });
}
