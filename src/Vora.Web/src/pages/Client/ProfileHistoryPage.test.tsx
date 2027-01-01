import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import ProfileHistoryPage from './ProfileHistoryPage';
import { serverVault } from '../../utils/serverVault';
import { StorageKeys } from '../../utils/storageKeys';

const mocks = vi.hoisted(() => ({
    getPlayHistory: vi.fn(),
    removePlayHistory: vi.fn(),
    confirm: vi.fn(),
    getUserAccount: vi.fn(),
}));

vi.mock('../../dialogs', () => ({ useDialog: () => ({ confirm: mocks.confirm, alert: vi.fn() }) }));
vi.mock('../../api/Users/userService', () => ({
    userService: { getPlayHistory: mocks.getPlayHistory, removePlayHistory: mocks.removePlayHistory, getUserAccount: mocks.getUserAccount },
}));

const tokenFor = (profileId: string, accountId: string) => `header.${btoa(JSON.stringify({ sub: profileId, accountId }))}.signature`;

const renderAt = (path: string) => render(
    <MemoryRouter initialEntries={[path]}>
        <Routes>
            <Route path="/history" element={<ProfileHistoryPage />} />
            <Route path="/server/:serverId/history" element={<ProfileHistoryPage />} />
        </Routes>
    </MemoryRouter>,
);

beforeEach(() => {
    localStorage.clear();
    localStorage.setItem(StorageKeys.userId, 'account-1');
    localStorage.setItem(StorageKeys.profileToken, tokenFor('profile-1', 'account-1'));
    serverVault.addOrUpdateServer({ id: 'home', name: 'Home', url: 'http://home', token: tokenFor('profile-1', 'account-1'), profileId: 'profile-1', isAdmin: false });
    serverVault.addOrUpdateServer({ id: 'second', name: 'Second', url: 'http://second', token: tokenFor('profile-2', 'account-2'), profileId: 'profile-2', isAdmin: false });
    serverVault.setActiveServerId('home');
    mocks.getPlayHistory.mockResolvedValue({ data: [], total: 0 });
    mocks.getUserAccount.mockResolvedValue({ profiles: [] });
});

afterEach(() => {
    cleanup();
    vi.clearAllMocks();
    localStorage.clear();
});

describe('ProfileHistoryPage on more than one server', () => {
    it("asks a second server for the history of that server's own account and profile", async () => {
        renderAt('/server/second/history');

        await waitFor(() => expect(mocks.getPlayHistory).toHaveBeenCalled());
        expect(mocks.getPlayHistory).toHaveBeenCalledWith('account-2', 'profile-2', 1, 25, '', 'All', 'second');
    });

    it('asks the primary server for the primary account and profile, as before', async () => {
        renderAt('/history');

        await waitFor(() => expect(mocks.getPlayHistory).toHaveBeenCalled());
        expect(mocks.getPlayHistory).toHaveBeenCalledWith('account-1', 'profile-1', 1, 25, '', 'All', undefined);
    });

    it("lists a second server's profiles for its admin from that server's account", async () => {
        localStorage.setItem(StorageKeys.isServerAdmin, 'true');
        renderAt('/server/second/history');

        await waitFor(() => expect(mocks.getUserAccount).toHaveBeenCalledWith('account-2', 'second'));
    });
});

describe('ProfileHistoryPage after a removal', () => {
    it('keeps a group open when its newest sitting is removed', async () => {
        const play = (sessionId: string) => ({ sessionId, title: 'Heat', type: 'Movie', timeStarted: '2026-10-06T03:16:54Z', timeStopped: '2026-10-06T04:16:54Z', durationMinutes: 60, pausedMinutes: 0 });
        const group = (...ids: string[]) => ({ ...play(ids[0]), isGrouped: true, subSessions: ids.map(play) });
        mocks.getPlayHistory.mockResolvedValue({ data: [group('c', 'b', 'a')], total: 1 });
        mocks.confirm.mockResolvedValue(true);
        mocks.removePlayHistory.mockResolvedValue({ removed: 1, stillPlaying: 0 });
        renderAt('/history');
        fireEvent.click(await screen.findByRole('button', { name: '+' }));

        mocks.getPlayHistory.mockResolvedValue({ data: [group('b', 'a')], total: 1 });
        fireEvent.click(screen.getAllByRole('button', { name: /^Remove Heat/ })[1]);

        await waitFor(() => expect(mocks.removePlayHistory).toHaveBeenCalledWith('account-1', ['c'], undefined));
        await waitFor(() => expect(screen.getAllByRole('button', { name: /^Remove Heat/ })).toHaveLength(3));
    });
});

describe('ProfileHistoryPage for a profile the server says cannot remove', () => {
    const page = { data: [{ sessionId: 'a', title: 'Heat', type: 'Movie', timeStarted: '2026-10-06T03:16:54Z', timeStopped: '2026-10-06T04:16:54Z', durationMinutes: 60, pausedMinutes: 0 }], total: 1 };

    it('shows the plays without the button or the menu', async () => {
        mocks.getPlayHistory.mockResolvedValue({ ...page, canRemove: false });
        renderAt('/history');

        fireEvent.contextMenu(await screen.findByText('Heat'));
        expect(screen.queryByRole('button', { name: /^Remove Heat/ })).toBeNull();
        expect(screen.queryByText('Remove from history')).toBeNull();
    });

    it('offers it on an older server, which does not say', async () => {
        mocks.getPlayHistory.mockResolvedValue(page);
        renderAt('/history');

        expect(await screen.findByRole('button', { name: /^Remove Heat/ })).toBeTruthy();
    });
});
