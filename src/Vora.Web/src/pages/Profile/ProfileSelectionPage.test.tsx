import { beforeEach, describe, expect, it, vi } from 'vitest';
import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { AxiosError, type AxiosResponse } from 'axios';
import ProfileSelectionPage from './ProfileSelectionPage';
import { authService } from '../../api/Auth/authService';
import { userService, type UserVM } from '../../api/Users/userService';
import { StorageKeys } from '../../utils/storageKeys';

vi.mock('../../dialogs', () => ({ useDialog: () => ({ alert: vi.fn() }) }));

const profile = (id: string, name: string) => ({ id, name, isAdmin: false, hasPin: false });
const account = (...profiles: ReturnType<typeof profile>[]) => ({ id: 'account', profiles }) as unknown as UserVM;

const openPage = () => render(
    <MemoryRouter initialEntries={['/profiles']}>
        <Routes>
            <Route path="/profiles" element={<ProfileSelectionPage />} />
            <Route path="/login" element={<h1>Sign-in page</h1>} />
        </Routes>
    </MemoryRouter>);

describe('ProfileSelectionPage', () => {
    beforeEach(() => {
        vi.restoreAllMocks();
        localStorage.clear();
        sessionStorage.clear();
        localStorage.setItem(StorageKeys.accountToken, 'account-token');
        localStorage.setItem(StorageKeys.userId, 'account');
    });

    it('stays and offers to try again when the server does not answer', async () => {
        const load = vi.spyOn(userService, 'getUserAccount')
            .mockRejectedValueOnce(new AxiosError('Network Error'))
            .mockResolvedValue(account(profile('a', 'Sam'), profile('b', 'Robin')));
        openPage();

        expect(await screen.findByRole('alert')).toHaveTextContent("Profiles couldn't be loaded");
        expect(screen.queryByText('Sign-in page')).not.toBeInTheDocument();
        expect(load).toHaveBeenCalledTimes(1);

        await userEvent.click(screen.getByRole('button', { name: 'Try again' }));

        expect(await screen.findByText('Robin')).toBeInTheDocument();
    });

    it('offers to sign in again', async () => {
        vi.spyOn(userService, 'getUserAccount').mockRejectedValue(new AxiosError('Network Error'));
        const logout = vi.spyOn(authService, 'logout').mockImplementation(() => { });
        openPage();

        await userEvent.click(await screen.findByRole('button', { name: 'Sign in again' }));

        expect(logout).toHaveBeenCalled();
    });

    it('leaves a refused sign-in to the redirect that is under way', async () => {
        const refused = new AxiosError('Unauthorized', undefined, undefined, undefined, { status: 401 } as AxiosResponse);
        const load = vi.spyOn(userService, 'getUserAccount').mockRejectedValue(refused);
        openPage();

        await vi.waitFor(() => expect(load).toHaveBeenCalled());
        await Promise.resolve();

        expect(screen.queryByRole('alert')).not.toBeInTheDocument();
    });

    it('says so when the only profile cannot be opened', async () => {
        vi.spyOn(userService, 'getUserAccount').mockResolvedValue(account(profile('a', 'Sam')));
        vi.spyOn(authService, 'exchangeProfileToken').mockRejectedValue(new AxiosError('Network Error'));
        openPage();

        expect(await screen.findByRole('alert')).toBeInTheDocument();
    });

    it('signs the account out before the sign-in page when it does not know whose it is', async () => {
        localStorage.removeItem(StorageKeys.userId);
        openPage();

        expect(await screen.findByText('Sign-in page')).toBeInTheDocument();
        expect(localStorage.getItem(StorageKeys.accountToken)).toBeNull();
    });
});
