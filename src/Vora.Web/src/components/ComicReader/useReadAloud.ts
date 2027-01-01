import { useEffect, useLayoutEffect, useRef, useState } from 'react';
import { useLatestCallback } from '../../hooks/useLatestCallback';
import type { Utterance } from '../Voices/deviceVoice';
import type { Speaker } from '../Voices/useSpeaker';
import { spokenText, type ComicTextRegion } from './spokenText';

export interface PlacedText extends ComicTextRegion {
    page: number;
}

interface Scene {
    key: string;
    texts: PlacedText[] | undefined;
    quietMs: number;
}

interface ReadAloudOptions {
    on: boolean;
    speaker: Speaker;
    scene: Scene;
    voiceFor: (text: PlacedText) => Omit<Utterance, 'text'>;
    onDone: () => void;
    onStuck: () => void;
    upcoming?: PlacedText[];
}

const LONGEST_WAIT_MS = 60_000;
const BREATH_MS = 250;
const AFTER_LAST_MS = 600;

export function useReadAloud({ on, speaker, scene, voiceFor, onDone, onStuck, upcoming }: ReadAloudOptions): PlacedText | null {
    const [speaking, setSpeaking] = useState<{ key: string; text: PlacedText } | null>(null);
    const place = useRef<{ key: string; at: number }>({ key: '', at: 0 });
    const { key, texts } = scene;
    const isKnown = texts !== undefined;
    const latest = useRef({ scene, voiceFor, upcoming });
    useLayoutEffect(() => { latest.current = { scene, voiceFor, upcoming }; });
    const done = useLatestCallback(onDone);
    const stuck = useLatestCallback(onStuck);

    useEffect(() => {
        if (!on) return;
        let live = true;
        let timer = 0;
        const wait = (ms: number) => new Promise<void>(resolve => { timer = window.setTimeout(resolve, ms); });
        const prepareNext = (texts: PlacedText[]) => {
            const text = [...texts, ...(latest.current.upcoming ?? [])].find(each => spokenText(each.text));
            if (text) void speaker.prepare({ ...latest.current.voiceFor(text), text: spokenText(text.text) });
        };
        const read = async () => {
            const { texts: toRead = [], quietMs } = latest.current.scene;
            if (place.current.key !== key) place.current = { key, at: 0 };
            for (let at = place.current.at; at < toRead.length; at++) {
                const words = spokenText(toRead[at].text);
                if (!words) continue;
                place.current = { key, at };
                setSpeaking({ key, text: toRead[at] });
                const speech = speaker.speak({ ...latest.current.voiceFor(toRead[at]), text: words });
                prepareNext(toRead.slice(at + 1));
                await speech;
                if (!live) return;
                await wait(at + 1 < toRead.length ? BREATH_MS : AFTER_LAST_MS);
                if (!live) return;
            }
            if (toRead.length === 0) await wait(quietMs);
            if (!live) return;
            place.current = { key: '', at: 0 };
            done();
        };
        if (isKnown) {
            read().catch(error => {
                console.warn('Failed to read aloud', error);
                if (live) stuck();
            });
        } else {
            timer = window.setTimeout(stuck, LONGEST_WAIT_MS);
        }
        return () => {
            live = false;
            window.clearTimeout(timer);
            speaker.stop();
        };
    }, [on, key, isKnown, speaker, done, stuck]);

    return on && speaking?.key === key ? speaking.text : null;
}
