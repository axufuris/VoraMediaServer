import { useSyncExternalStore } from 'react';
import { downloadsBridge, isOffline } from './offlineMode';

const ASK_EVERY_MS = 30_000;

export interface ServerReturn {
    isBack: boolean;
    isAsking: boolean;
}

let state: ServerReturn = { isBack: false, isAsking: false };
let timer = 0;
const listeners = new Set<() => void>();

const update = (patch: Partial<ServerReturn>): void => {
    state = { ...state, ...patch };
    for (const listener of listeners) listener();
};

export const serverAnswers = async (): Promise<boolean> =>
    await downloadsBridge()?.serverAnswers().catch(() => false) ?? false;

const look = async (): Promise<void> => {
    const isBack = await serverAnswers();
    if (isBack !== state.isBack) update({ isBack });
};

const onOnline = (): void => { void look(); };

const subscribe = (listener: () => void): (() => void) => {
    listeners.add(listener);
    if (listeners.size === 1 && isOffline()) {
        timer = window.setInterval(onOnline, ASK_EVERY_MS);
        window.addEventListener('online', onOnline);
    }
    return () => {
        listeners.delete(listener);
        if (listeners.size > 0) return;
        window.clearInterval(timer);
        window.removeEventListener('online', onOnline);
    };
};

export const useServerReturn = (): ServerReturn => useSyncExternalStore(subscribe, () => state);

export async function askForServer(): Promise<void> {
    update({ isAsking: true });
    await look();
    update({ isAsking: false });
}
