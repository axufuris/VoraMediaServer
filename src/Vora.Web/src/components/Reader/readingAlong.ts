import { useSyncExternalStore } from 'react';

let audiobook: string | null = null;
const listeners = new Set<() => void>();

const subscribe = (listener: () => void): (() => void) => {
    listeners.add(listener);
    return () => listeners.delete(listener);
};

export function setReadingAlong(audiobookId: string | null): void {
    audiobook = audiobookId;
    listeners.forEach(listener => listener());
}

export const useReadingAlong = (): string | null => useSyncExternalStore(subscribe, () => audiobook);
