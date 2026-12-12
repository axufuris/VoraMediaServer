import { StorageKeys } from './storageKeys';

export function autoPlayTrailers(): boolean {
    try {
        return localStorage.getItem(StorageKeys.autoPlayTrailers) !== 'false';
    } catch {
        return true;
    }
}

export function setAutoPlayTrailers(on: boolean): void {
    try {
        localStorage.setItem(StorageKeys.autoPlayTrailers, on ? 'true' : 'false');
    } catch {
        /* storage unavailable — the choice lasts until the page closes */
    }
}
