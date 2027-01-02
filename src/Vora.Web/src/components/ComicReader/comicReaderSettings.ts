import { useCallback, useMemo, useState } from 'react';
import { keptSpeed, ownSpeed } from '../Voices/aloudSpeed';
import type { PageFit } from './pageFit';

export type ComicView = 'single' | 'spreads' | 'webtoon';

export interface ComicReaderSettings {
    view: ComicView;
    fit: PageFit;
    wholePageFirst: boolean;
    tipsSeen: boolean;
    speed: number;
    readSounds: boolean;
    narratorVoice: string;
    dialogueVoice: string;
}

type KeptSettings = Omit<ComicReaderSettings, 'speed'> & { ownSpeed?: number };

export const SETTINGS_KEY = 'comic_reader_settings';
export const VIEWS: ComicView[] = ['single', 'spreads', 'webtoon'];
const FITS: PageFit[] = ['page', 'width', 'height', 'original'];
const DEFAULTS: KeptSettings = { view: 'single', fit: 'page', wholePageFirst: true, tipsSeen: false, readSounds: false, narratorVoice: '', dialogueVoice: '' };

export function readSettings(): KeptSettings {
    try {
        const saved = JSON.parse(localStorage.getItem(SETTINGS_KEY) ?? '{}') as Partial<KeptSettings & ComicReaderSettings> | null;
        return {
            view: VIEWS.find(view => view === saved?.view) ?? DEFAULTS.view,
            fit: FITS.find(fit => fit === saved?.fit) ?? DEFAULTS.fit,
            wholePageFirst: saved?.wholePageFirst !== false,
            tipsSeen: saved?.tipsSeen === true,
            ownSpeed: ownSpeed(saved),
            readSounds: saved?.readSounds === true,
            narratorVoice: typeof saved?.narratorVoice === 'string' ? saved.narratorVoice : '',
            dialogueVoice: typeof saved?.dialogueVoice === 'string' ? saved.dialogueVoice : '',
        };
    } catch {
        return DEFAULTS;
    }
}

function saveSettings(settings: KeptSettings) {
    try {
        localStorage.setItem(SETTINGS_KEY, JSON.stringify(settings));
    } catch { /* storage is full or blocked, so the choice lasts until the reader closes */ }
}

export function useComicReaderSettings(usualSpeed: number, ownView?: ComicView, onOwnView?: (view: ComicView) => void): [ComicReaderSettings, (change: Partial<ComicReaderSettings>) => void] {
    const [settings, setSettings] = useState(() => ({ ...readSettings(), ...(ownView && { view: ownView }) }));
    const hasOwnView = ownView !== undefined;
    const change = useCallback(({ speed, ...rest }: Partial<ComicReaderSettings>) => {
        const next: Partial<KeptSettings> = { ...rest, ...(speed !== undefined && { ownSpeed: keptSpeed(speed, usualSpeed) }) };
        setSettings(before => ({ ...before, ...next }));
        const { view, ...others } = next;
        if (hasOwnView && view) onOwnView?.(view);
        saveSettings({ ...readSettings(), ...(hasOwnView ? others : next) });
    }, [hasOwnView, onOwnView, usualSpeed]);
    const shown = useMemo(() => {
        const { ownSpeed: own, ...rest } = settings;
        return { ...rest, speed: own ?? usualSpeed };
    }, [settings, usualSpeed]);
    return [shown, change];
}
