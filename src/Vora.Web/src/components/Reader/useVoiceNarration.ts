import { useCallback, useEffect, useLayoutEffect, useMemo, useRef, useState } from 'react';
import { usePlayer } from '../../contexts/usePlayer';
import { hasDeviceVoice, type Utterance } from '../Voices/deviceVoice';
import { useSpeaker, VORA_VOICE } from '../Voices/useSpeaker';
import type { VoraVoices } from '../Voices/useVoraVoices';
import type { AloudSettings } from './aloudSettings';
import type { ReadAlongPlayer } from './BookReader';

const AHEAD = 6;
const BETWEEN_PAGES_MS = 700;

interface Sentence {
    href: string;
    text: string;
}

interface SpokenPage {
    href: string;
    items: { text: string }[];
}

interface VoiceNarrationOptions {
    address: string | null;
    settings: AloudSettings;
    voraVoices?: VoraVoices;
    language?: string;
    onFailed: () => void;
}

async function readSentences(address: string): Promise<Sentence[]> {
    const response = await fetch(`${address}narration.json`);
    if (!response.ok) throw new Error(`The sentences could not be loaded (${response.status})`);
    return (await response.json() as SpokenPage[]).flatMap(({ href, items }) => items.map(({ text }) => ({ href, text })));
}

export function spokenLanguage(language?: string | null): string | undefined {
    const spoken = language?.trim().toLowerCase().split(/[-_]/)[0];
    return !spoken || spoken.startsWith('en') ? undefined : spoken;
}

export function useVoiceNarration({ address, settings, voraVoices, language, onFailed }: VoiceNarrationOptions): ReadAlongPlayer | undefined {
    const { isPlaying: otherPlays, togglePlayPause } = usePlayer();
    const speaker = useSpeaker(voraVoices);
    const [place, setPlace] = useState(0);
    const [playing, setPlaying] = useState(false);
    const [started, setStarted] = useState(false);
    const [finished, setFinished] = useState(false);
    const turn = useRef(0);
    const loaded = useRef<{ address: string; sentences: Promise<Sentence[]> } | null>(null);
    const latest = useRef({ settings, voraVoices, language, onFailed });
    useLayoutEffect(() => { latest.current = { settings, voraVoices, language, onFailed }; });

    const canSpeak = address !== null && ((voraVoices !== undefined && !language) || hasDeviceVoice());

    const pause = useCallback(() => {
        turn.current++;
        speaker.stop();
        setPlaying(false);
    }, [speaker]);

    const readFrom = useCallback(async (from: number) => {
        if (!address) return;
        const mine = ++turn.current;
        speaker.stop();
        setPlace(from);
        setPlaying(true);
        setStarted(true);
        setFinished(false);
        const utterance = ({ text }: Sentence): Utterance => {
            const { settings: { voice, speed }, voraVoices: vora, language: spoken } = latest.current;
            const automatic = vora ? VORA_VOICE + (vora.list.inUse?.ebook ?? vora.list.defaultVoice) : '';
            return { text, voice: voice || automatic, language: spoken, speed, isNarrator: false };
        };
        const prepareInOrder = async (coming: Sentence[]) => {
            for (const sentence of coming) {
                if (mine !== turn.current) return;
                await speaker.prepare(utterance(sentence));
            }
        };
        try {
            if (loaded.current?.address !== address) loaded.current = { address, sentences: readSentences(address) };
            const sentences = await loaded.current.sentences;
            for (let at = from; at < sentences.length; at++) {
                if (mine !== turn.current) return;
                setPlace(at);
                const speech = speaker.speak(utterance(sentences[at]));
                void prepareInOrder(sentences.slice(at, at + 1 + AHEAD));
                await speech;
                if (mine === turn.current && sentences[at + 1] && sentences[at + 1].href !== sentences[at].href) await new Promise(resolve => window.setTimeout(resolve, BETWEEN_PAGES_MS));
            }
            if (mine !== turn.current) return;
            setPlaying(false);
            setStarted(false);
            setFinished(true);
        } catch (error) {
            if (mine !== turn.current) return;
            console.error('The book could not be read aloud', error);
            loaded.current = null;
            turn.current++;
            setPlaying(false);
            setStarted(false);
            latest.current.onFailed();
        }
    }, [address, speaker]);

    useEffect(() => () => { turn.current++; }, []);

    useEffect(() => {
        // eslint-disable-next-line react-hooks/set-state-in-effect
        if (otherPlays) pause();
    }, [otherPlays, pause]);

    return useMemo(() => {
        if (!canSpeak) return undefined;
        const play = (from: number) => {
            if (otherPlays) togglePlayPause();
            void readFrom(from);
        };
        return {
            seconds: place, playing, started, finished,
            onToggle: from => {
                if (from !== undefined) play(from);
                else if (playing) pause();
                else play(place);
            },
            onSeek: play,
        };
    }, [canSpeak, finished, otherPlays, pause, place, playing, readFrom, started, togglePlayPause]);
}
