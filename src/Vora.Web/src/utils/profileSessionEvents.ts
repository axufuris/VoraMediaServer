import { StorageKeys, getProfileIdFromToken } from './storageKeys';

const PROFILE_LEFT = 'vora:profile-left';

export function announceProfileLeft(): void {
    window.dispatchEvent(new Event(PROFILE_LEFT));
}

export function onProfileLeft(listener: () => void): () => void {
    const onStorage = (event: StorageEvent) => {
        if (event.key === null) listener();
        else if (event.key === StorageKeys.profileToken && getProfileIdFromToken(event.oldValue) !== getProfileIdFromToken(event.newValue)) listener();
    };
    window.addEventListener(PROFILE_LEFT, listener);
    window.addEventListener('storage', onStorage);
    return () => {
        window.removeEventListener(PROFILE_LEFT, listener);
        window.removeEventListener('storage', onStorage);
    };
}
