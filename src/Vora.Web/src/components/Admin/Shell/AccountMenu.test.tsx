import { beforeEach, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import AccountMenu from './AccountMenu';
import { DialogProvider } from '../../../dialogs';
import { serverVault } from '../../../utils/serverVault';
import { StorageKeys } from '../../../utils/storageKeys';

beforeEach(() => {
    localStorage.clear();
    vi.stubGlobal('location', { ...window.location, href: 'http://localhost/admin', pathname: '/admin' });
});

it('leaves no sign-in behind when signing out', async () => {
    serverVault.addOrUpdateServer({ id: 'home', name: 'Home', url: 'https://vora.example.com', token: 'profile', profileId: 'p', isAdmin: true });
    serverVault.setActiveServerId('home');
    localStorage.setItem(StorageKeys.accountToken, 'account');
    localStorage.setItem(StorageKeys.profileToken, 'profile');
    render(<MemoryRouter><DialogProvider><AccountMenu /></DialogProvider></MemoryRouter>);

    fireEvent.click(screen.getByTitle('Account'));
    fireEvent.click(screen.getByText('Sign out'));

    await waitFor(() => expect(window.location.href).toBe('/login'));
    expect(localStorage.getItem(StorageKeys.accountToken)).toBeNull();
    expect(localStorage.getItem(StorageKeys.profileToken)).toBeNull();
    expect(serverVault.getServers()).toEqual([]);
});
