import { useCallback, useState } from 'react';
import { keptSpeed, ownSpeed } from '../Voices/aloudSpeed';

export interface AloudSettings {
    voice: string;
    speed: number;
}

interface KeptSettings {
    voice: string;
    ownSpeed?: number;
}

const SETTINGS_KEY = 'reader_aloud_settings';

function readSettings(): KeptSettings {
    try {
        const saved = JSON.parse(localStorage.getItem(SETTINGS_KEY) ?? '{}') as Partial<KeptSettings & AloudSettings> | null;
        return { voice: typeof saved?.voice === 'string' ? saved.voice : '', ownSpeed: ownSpeed(saved) };
    } catch {
        return { voice: '' };
    }
}

export function useAloudSettings(usualSpeed: number): [AloudSettings, (change: Partial<AloudSettings>) => void] {
    const [settings, setSettings] = useState(readSettings);
    const change = useCallback(({ voice, speed }: Partial<AloudSettings>) => {
        const next = { ...(voice !== undefined && { voice }), ...(speed !== undefined && { ownSpeed: keptSpeed(speed, usualSpeed) }) };
        setSettings(before => ({ ...before, ...next }));
        try {
            localStorage.setItem(SETTINGS_KEY, JSON.stringify({ ...readSettings(), ...next }));
        } catch { /* storage is full or blocked, so the choice lasts until the book closes */ }
    }, [usualSpeed]);
    return [{ voice: settings.voice, speed: settings.ownSpeed ?? usualSpeed }, change];
}
