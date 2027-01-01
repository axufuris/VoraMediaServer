import { useCallback, useState } from 'react';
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

export const SETTINGS_KEY = 'comic_reader_settings';
export const VIEWS: ComicView[] = ['single', 'spreads', 'webtoon'];
const FITS: PageFit[] = ['page', 'width', 'height', 'original'];
export const SPEEDS = [0.75, 1, 1.25, 1.5];
const DEFAULTS: ComicReaderSettings = { view: 'single', fit: 'page', wholePageFirst: true, tipsSeen: false, speed: 1, readSounds: false, narratorVoice: '', dialogueVoice: '' };

export function readSettings(): ComicReaderSettings {
    try {
        const saved = JSON.parse(localStorage.getItem(SETTINGS_KEY) ?? '{}') as Partial<ComicReaderSettings> | null;
        return {
            view: VIEWS.find(view => view === saved?.view) ?? DEFAULTS.view,
            fit: FITS.find(fit => fit === saved?.fit) ?? DEFAULTS.fit,
            wholePageFirst: saved?.wholePageFirst !== false,
            tipsSeen: saved?.tipsSeen === true,
            speed: SPEEDS.find(speed => speed === saved?.speed) ?? DEFAULTS.speed,
            readSounds: saved?.readSounds === true,
            narratorVoice: typeof saved?.narratorVoice === 'string' ? saved.narratorVoice : '',
            dialogueVoice: typeof saved?.dialogueVoice === 'string' ? saved.dialogueVoice : '',
        };
    } catch {
        return DEFAULTS;
    }
}

function saveSettings(settings: ComicReaderSettings) {
    try {
        localStorage.setItem(SETTINGS_KEY, JSON.stringify(settings));
    } catch { /* storage is full or blocked, so the choice lasts until the reader closes */ }
}

export function useComicReaderSettings(ownView?: ComicView, onOwnView?: (view: ComicView) => void): [ComicReaderSettings, (change: Partial<ComicReaderSettings>) => void] {
    const [settings, setSettings] = useState(() => ({ ...readSettings(), ...(ownView && { view: ownView }) }));
    const hasOwnView = ownView !== undefined;
    const change = useCallback((next: Partial<ComicReaderSettings>) => {
        setSettings(before => ({ ...before, ...next }));
        const { view, ...others } = next;
        if (hasOwnView && view) onOwnView?.(view);
        saveSettings({ ...readSettings(), ...(hasOwnView ? others : next) });
    }, [hasOwnView, onOwnView]);
    return [settings, change];
}
