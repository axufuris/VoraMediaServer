import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import ServerManagerModal from './ServerManagerModal';
import { serverVault } from '../../utils/serverVault';
import { StorageKeys } from '../../utils/storageKeys';
import { onProfileLeft } from '../../utils/profileSessionEvents';
import type { UserVM } from '../../api/Users/userService';

const mocks = vi.hoisted(() => ({
    exchange: vi.fn(),
    account: vi.fn(),
}));

vi.mock('../../api/Auth/authService', () => ({
    authService: {
        exchangeProfileTokenWithToken: mocks.exchange,
        probeServer: () => Promise.resolve({ serverName: 'Home' }),
    },
}));
vi.mock('../../api/Users/userService', () => ({ userService: { getUserAccountWithToken: mocks.account } }));
vi.mock('../../dialogs', () => ({
    useDialog: () => ({ alert: () => Promise.resolve(), confirm: () => Promise.resolve(true), prompt: () => Promise.resolve(null) }),
}));

const tokenFor = (profileId: string) => `header.${btoa(JSON.stringify({ sub: profileId }))}.signature`;

const account = {
    id: 'user-1',
    profiles: [
        { id: 'profile-1', name: 'Andy', hasPin: false },
        { id: 'profile-2', name: 'Kids', hasPin: false },
    ],
} as UserVM;

let stop = () => { };

beforeEach(() => {
    localStorage.clear();
    localStorage.setItem(StorageKeys.userId, 'user-1');
    localStorage.setItem(StorageKeys.profileToken, tokenFor('profile-1'));
    serverVault.addOrUpdateServer({ id: 'home', name: 'Home', url: 'http://home', token: tokenFor('profile-1'), profileId: 'profile-1', isAdmin: false });
    serverVault.setActiveServerId('home');
    mocks.account.mockResolvedValue(account);
});

afterEach(() => {
    stop();
    vi.clearAllMocks();
    localStorage.clear();
});

const switchTo = async (profileName: string) => {
    render(<ServerManagerModal isOpen onClose={() => { }} onServerAdded={() => { }} />);
    fireEvent.click(await screen.findByTitle('Switch Profile'));
    fireEvent.click(await screen.findByText(profileName));
};

describe('ServerManagerModal switching the profile on a server', () => {
    it('tells the player when the active server moves to another profile', async () => {
        const left = vi.fn();
        stop = onProfileLeft(left);
        mocks.exchange.mockResolvedValue(tokenFor('profile-2'));

        await switchTo('Kids');

        await waitFor(() => expect(localStorage.getItem(StorageKeys.profileToken)).toBe(tokenFor('profile-2')));
        expect(left).toHaveBeenCalledTimes(1);
    });

    it('says nothing when the same profile is picked again', async () => {
        const left = vi.fn();
        stop = onProfileLeft(left);
        mocks.exchange.mockResolvedValue(tokenFor('profile-1'));

        await switchTo('Andy');

        await waitFor(() => expect(mocks.exchange).toHaveBeenCalled());
        await waitFor(() => expect(localStorage.getItem(`profile_name_home`)).toBe('Andy'));
        expect(left).not.toHaveBeenCalled();
    });
});
