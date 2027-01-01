import { useSyncExternalStore } from 'react';
import type { BookStreamQuality } from '../api/Books/bookService';

const STORAGE_KEY = 'audiobook_player_settings';

export type AudiobookQuality = 'Original' | 'High' | 'DataSaver';

export interface AudiobookSettings {
    quality: AudiobookQuality;
    rewindAfterPause: boolean;
    skipSilence: boolean;
    boostVoices: boolean;
}

export const DEFAULT_AUDIOBOOK_SETTINGS: AudiobookSettings = {
    quality: 'Original',
    rewindAfterPause: true,
    skipSilence: false,
    boostVoices: false,
};

export const AUDIOBOOK_QUALITIES: readonly { value: AudiobookQuality; label: string }[] = [
    { value: 'Original', label: 'Original' },
    { value: 'High', label: 'High' },
    { value: 'DataSaver', label: 'Data saver (64 kb/s)' },
];

const STREAM_QUALITY: Record<AudiobookQuality, BookStreamQuality | undefined> = {
    Original: undefined,
    High: 'high',
    DataSaver: 'low',
};

export const streamQualityOf = (quality: AudiobookQuality): BookStreamQuality | undefined => STREAM_QUALITY[quality];

const listeners = new Set<() => void>();

function read(): AudiobookSettings {
    try {
        const saved = localStorage.getItem(STORAGE_KEY);
        if (!saved) return DEFAULT_AUDIOBOOK_SETTINGS;
        const parsed = JSON.parse(saved) as Partial<AudiobookSettings> | null;
        const quality = AUDIOBOOK_QUALITIES.some(option => option.value === parsed?.quality) ? parsed?.quality : undefined;
        return {
            quality: quality ?? DEFAULT_AUDIOBOOK_SETTINGS.quality,
            rewindAfterPause: parsed?.rewindAfterPause ?? DEFAULT_AUDIOBOOK_SETTINGS.rewindAfterPause,
            skipSilence: parsed?.skipSilence ?? DEFAULT_AUDIOBOOK_SETTINGS.skipSilence,
            boostVoices: parsed?.boostVoices ?? DEFAULT_AUDIOBOOK_SETTINGS.boostVoices,
        };
    } catch {
        return DEFAULT_AUDIOBOOK_SETTINGS;
    }
}

let current: AudiobookSettings | null = null;

export const audiobookSettingsStore = {
    get: (): AudiobookSettings => (current ??= read()),
    set: (change: Partial<AudiobookSettings>): void => {
        current = { ...audiobookSettingsStore.get(), ...change };
        try { localStorage.setItem(STORAGE_KEY, JSON.stringify(current)); } catch { /* ignore */ }
        listeners.forEach(listener => listener());
    },
    reload: (): void => { current = null; },
};

const subscribe = (listener: () => void) => {
    listeners.add(listener);
    return () => { listeners.delete(listener); };
};

export const useAudiobookSettings = (): AudiobookSettings => useSyncExternalStore(subscribe, audiobookSettingsStore.get);
