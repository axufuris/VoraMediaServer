import { afterEach, describe, expect, it, vi } from 'vitest';
import { authService } from './authService';
import { onProfileLeft } from '../../utils/profileSessionEvents';
import { StorageKeys } from '../../utils/storageKeys';

vi.mock('../../hooks/useSignalREvent', () => ({ disconnectSignalR: () => { } }));

let stop = () => { };
afterEach(() => {
    stop();
    vi.restoreAllMocks();
});

describe('authService.logout', () => {
    it('clears the tokens and tells the player the profile is left', () => {
        const left = vi.fn();
        stop = onProfileLeft(left);
        const location = { ...window.location, href: '/' };
        vi.spyOn(window, 'location', 'get').mockReturnValue(location);
        localStorage.setItem(StorageKeys.profileToken, 'token');

        authService.logout();

        expect(left).toHaveBeenCalledTimes(1);
        expect(localStorage.getItem(StorageKeys.profileToken)).toBeNull();
        expect(location.href).toBe('/login');
    });
});
