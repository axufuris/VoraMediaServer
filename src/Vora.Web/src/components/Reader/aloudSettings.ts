import { useCallback, useState } from 'react';

export interface AloudSettings {
    voice: string;
    speed: number;
}

export const ALOUD_SPEEDS = [0.75, 1, 1.25, 1.5, 1.75, 2];
const SETTINGS_KEY = 'reader_aloud_settings';
const DEFAULTS: AloudSettings = { voice: '', speed: 1 };

function readSettings(): AloudSettings {
    try {
        const saved = JSON.parse(localStorage.getItem(SETTINGS_KEY) ?? '{}') as Partial<AloudSettings> | null;
        return {
            voice: typeof saved?.voice === 'string' ? saved.voice : DEFAULTS.voice,
            speed: ALOUD_SPEEDS.find(speed => speed === saved?.speed) ?? DEFAULTS.speed,
        };
    } catch {
        return DEFAULTS;
    }
}

export function useAloudSettings(): [AloudSettings, (change: Partial<AloudSettings>) => void] {
    const [settings, setSettings] = useState(readSettings);
    const change = useCallback((next: Partial<AloudSettings>) => {
        setSettings(before => ({ ...before, ...next }));
        try {
            localStorage.setItem(SETTINGS_KEY, JSON.stringify({ ...readSettings(), ...next }));
        } catch { /* storage is full or blocked, so the choice lasts until the book closes */ }
    }, []);
    return [settings, change];
}
