import { describe, it, expect, vi, beforeEach } from 'vitest';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import AccountSettingsPage from './AccountSettingsPage';
import * as serverSettingOptions from '../../utils/serverSettingOptions';
import { StorageKeys } from '../../utils/storageKeys';
import { serverVault } from '../../utils/serverVault';
import type { UserVM } from '../../api/Users/userService';

const updateProfile = vi.fn<(...args: unknown[]) => Promise<void>>(() => Promise.resolve());
const getUserAccount = vi.fn<(userId: string, serverId?: string) => Promise<UserVM>>();

const account = {
    id: 'acct-1',
    email: 'andy@example.com',
    displayName: 'Andy',
    isAdmin: false,
    emailNotifyOnRequestAvailable: true,
    profiles: [{ id: 'profile-1', name: 'Andy', isAdmin: false, hasPin: false, accessSchedules: [] }],
} as unknown as UserVM;

vi.mock('../../api/Users/userService', () => ({
    userService: { getUserAccount: (userId: string, serverId?: string) => getUserAccount(userId, serverId), updateAccount: () => Promise.resolve() },
}));
vi.mock('../../api/Media/libraryService', () => ({
    libraryService: { getLibraries: () => Promise.resolve([]) },
}));
vi.mock('../../api/Users/profileService', () => ({
    profileService: { createProfile: () => Promise.resolve(), updateProfile: (...args: unknown[]) => updateProfile(...args), deleteProfile: () => Promise.resolve(), getMyAccessHours: () => Promise.resolve({ isLimited: false, isOpen: true, timeZone: 'America/Chicago' }) },
}));
vi.mock('../../api/Users/userImageService', () => ({
    userImageService: { uploadImage: () => Promise.resolve('') },
}));
vi.mock('../../api/Music/musicService', () => ({
    musicService: {
        startLastFmAuth: () => Promise.resolve({ authUrl: '', token: '' }),
        completeLastFmAuth: () => Promise.resolve(),
        disconnectLastFm: () => Promise.resolve(),
        getScrobblingStatus: () => Promise.resolve({ listenBrainz: { available: true, linked: false }, lastFm: { available: false, linked: false } }),
        linkListenBrainz: () => Promise.resolve({ username: '' }),
        unlinkListenBrainz: () => Promise.resolve(),
    },
}));
const getPlaylists = vi.fn<(userId: string, profileId?: string, serverId?: string) => Promise<never[]>>(() => Promise.resolve([]));
vi.mock('../../api/Iptv/iptvClientService', () => ({
    iptvClientService: { getPlaylists: (userId: string, profileId?: string, serverId?: string) => getPlaylists(userId, profileId, serverId) },
}));
vi.mock('../../api/Auth/authService', () => ({
    authService: { getSetupStatus: () => Promise.resolve({ emailEnabled: false }) },
}));
vi.mock('../../components/LibraryMigration/ReadingImportPanel', () => ({ default: () => null }));
vi.mock('../../components/LibraryMigration/ReadingServerImportPanel', () => ({ default: () => null }));
vi.mock('../../components/LibraryMigration/PlexImportPanel', () => ({
    default: ({ serverId }: { serverId?: string }) => <section>Import from Plex{serverId ? ` on ${serverId}` : ''}</section>,
}));
const alertDialog = vi.hoisted(() => vi.fn(() => Promise.resolve()));
vi.mock('../../dialogs', () => ({
    useDialog: () => ({ alert: alertDialog, confirm: () => Promise.resolve(true), prompt: () => Promise.resolve(null) }),
}));

const renderPage = () => render(
    <MemoryRouter>
        <div data-vora-client="">
            <AccountSettingsPage />
        </div>
    </MemoryRouter>,
);

describe('AccountSettingsPage', () => {
    beforeEach(() => {
        localStorage.clear();
        localStorage.setItem(StorageKeys.userId, 'acct-1');
        localStorage.setItem(StorageKeys.isProfileAdmin, 'true');
        getUserAccount.mockReset();
    });

    it('spins while the profile is on its way', async () => {
        let release: (value: UserVM) => void = () => { };
        getUserAccount.mockReturnValue(new Promise<UserVM>(resolve => { release = resolve; }));

        renderPage();

        expect(screen.getByRole('status')).toBeInTheDocument();
        expect(screen.getByText('Loading account settings…')).toBeInTheDocument();

        release(account);
        await waitFor(() => expect(screen.queryByRole('status')).toBeNull());
    });

    it('says what went wrong instead of spinning forever', async () => {
        getUserAccount.mockRejectedValue(new Error('offline'));
        vi.spyOn(console, 'error').mockImplementation(() => { });

        renderPage();

        const alert = await screen.findByRole('alert');
        expect(alert).toHaveTextContent('We could not load your profile');
        expect(screen.queryByRole('status')).toBeNull();
        expect(screen.getByRole('button', { name: 'Try again' })).toBeInTheDocument();
    });

    it('loads again when the viewer retries', async () => {
        getUserAccount.mockRejectedValueOnce(new Error('offline')).mockResolvedValue(account);
        vi.spyOn(console, 'error').mockImplementation(() => { });
        renderPage();

        (await screen.findByRole('button', { name: 'Try again' })).click();

        await waitFor(() => expect(screen.queryByRole('alert')).toBeNull());
        expect(getUserAccount).toHaveBeenCalledTimes(2);
    });

    it('renders the form once the profile arrives', async () => {
        getUserAccount.mockResolvedValue(account);

        renderPage();

        expect(await screen.findByDisplayValue('andy@example.com')).toBeInTheDocument();
        expect(screen.queryByRole('status')).toBeNull();
        expect(screen.queryByRole('alert')).toBeNull();
    });

    it('limits comics by age apart from books, and keeps a limit that is already set', async () => {
        const kid = { id: 'profile-2', name: 'Kid', isAdmin: false, hasPin: false, accessSchedules: [], allowedComicRatings: ['All Ages'] };
        getUserAccount.mockResolvedValue({ ...account, profiles: [...account.profiles, kid] } as unknown as UserVM);
        renderPage();

        fireEvent.click(await screen.findByText('Kid'));
        fireEvent.click(await screen.findByText('Parental Controls'));
        expect(screen.getByLabelText('Allow All')).not.toBeChecked();
        const comics = within(screen.getByRole('group', { name: 'Comics' }));
        expect(comics.getByLabelText('All Ages')).toBeChecked();
        fireEvent.click(comics.getByLabelText('Kids 7+'));
        fireEvent.click(screen.getByRole('button', { name: 'Save Profile' }));

        await waitFor(() => expect(updateProfile).toHaveBeenCalledTimes(1));
        expect(updateProfile.mock.calls[0].slice(-2)).toEqual([[], ['All Ages', 'Kids 7+']]);
    });

    it('shows a saved rating it does not list, and lets it be taken off and put back', async () => {
        const kid = { id: 'profile-2', name: 'Kid', isAdmin: false, hasPin: false, accessSchedules: [], allowedMovieRatings: ['FSK 6'] };
        getUserAccount.mockResolvedValue({ ...account, profiles: [...account.profiles, kid] } as unknown as UserVM);
        renderPage();

        fireEvent.click(await screen.findByText('Kid'));
        fireEvent.click(await screen.findByText('Parental Controls'));
        const unlisted = within(screen.getByRole('group', { name: 'Movies' })).getByLabelText('FSK 6');
        expect(unlisted).toBeChecked();
        fireEvent.click(unlisted);
        expect(unlisted).not.toBeChecked();
        fireEvent.click(unlisted);
        expect(unlisted).toBeChecked();
        expect(within(screen.getByRole('group', { name: 'TV Shows' })).queryByLabelText('FSK 6')).toBeNull();
    });

    it('says what the allowed hours do and in which time zone, and why a time was refused', async () => {
        vi.spyOn(serverSettingOptions, 'browserTimeZone').mockReturnValue('America/Chicago');
        const kid = { id: 'profile-2', name: 'Kid', isAdmin: false, hasPin: false, accessSchedules: [{ dayOfWeek: 1, startTime: '20:00', endTime: '02:00', timeZone: 'Asia/Tokyo' }] };
        getUserAccount.mockResolvedValue({ ...account, profiles: [...account.profiles, kid] } as unknown as UserVM);
        renderPage();

        fireEvent.click(await screen.findByText('Kid'));
        fireEvent.click(await screen.findByText('Schedule'));
        expect(await screen.findByText(/Times are in your time zone \(America\/Chicago\)/)).toBeInTheDocument();
        expect(screen.getByText('Shown in your time zone. It was set in Asia/Tokyo.')).toBeInTheDocument();

        updateProfile.mockRejectedValueOnce(new Error('"" isn\'t a time. Write it like 08:00.'));
        fireEvent.click(screen.getByRole('button', { name: 'Save Profile' }));
        await waitFor(() => expect(alertDialog).toHaveBeenCalledWith('Failed to save profile: "" isn\'t a time. Write it like 08:00.'));
    });

    it('offers the Plex import at the bottom, under the profiles', async () => {
        getUserAccount.mockResolvedValue(account);

        renderPage();

        const plex = await screen.findByText('Import from Plex');
        const profiles = screen.getByRole('heading', { name: 'Managed Profiles' });
        expect(profiles.compareDocumentPosition(plex) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
    });

    it('tells a signed-out device what is wrong rather than loading nothing', async () => {
        localStorage.removeItem(StorageKeys.userId);

        renderPage();

        expect(await screen.findByRole('alert')).toHaveTextContent('not signed in');
        expect(getUserAccount).not.toHaveBeenCalled();
    });
});

describe('AccountSettingsPage on a second server', () => {
    const tokenFor = (profileId: string, accountId: string) => `header.${btoa(JSON.stringify({ sub: profileId, accountId }))}.signature`;

    beforeEach(() => {
        localStorage.clear();
        localStorage.setItem(StorageKeys.userId, 'acct-1');
        localStorage.setItem(StorageKeys.isProfileAdmin, 'false');
        localStorage.setItem(StorageKeys.profileToken, tokenFor('profile-1', 'acct-1'));
        serverVault.addOrUpdateServer({ id: 'second', name: 'Second', url: 'http://second', token: tokenFor('profile-2', 'acct-2'), profileId: 'profile-2', isAdmin: false });
        getUserAccount.mockReset();
        getUserAccount.mockResolvedValue({
            ...account,
            profiles: [{ id: 'profile-2', name: 'Andy on Second', isAdmin: false, hasPin: false, accessSchedules: [] }],
        } as unknown as UserVM);
    });

    it("opens that server's own profile, with its connections, for a profile that is not the main one", async () => {
        render(
            <MemoryRouter initialEntries={['/server/second/account']}>
                <div data-vora-client="">
                    <Routes><Route path="/server/:serverId/account" element={<AccountSettingsPage />} /></Routes>
                </div>
            </MemoryRouter>,
        );

        expect(await screen.findByDisplayValue('Andy on Second')).toBeInTheDocument();
        expect(screen.getByRole('tab', { name: 'Connections' })).toBeInTheDocument();
        expect(getUserAccount).toHaveBeenCalledWith('acct-2', 'second');
        expect(getUserAccount).not.toHaveBeenCalledWith('acct-1', expect.anything());
    });

    it('offers a profile that is not the main one its own Plex import, on that server', async () => {
        render(
            <MemoryRouter initialEntries={['/server/second/account']}>
                <div data-vora-client="">
                    <Routes><Route path="/server/:serverId/account" element={<AccountSettingsPage />} /></Routes>
                </div>
            </MemoryRouter>,
        );

        expect(await screen.findByText('Import from Plex on second')).toBeInTheDocument();
        expect(screen.getByDisplayValue('Andy on Second')).toBeInTheDocument();
    });
});

describe('AccountSettingsPage under a server id', () => {
    const tokenFor = (profileId: string, accountId: string) => `header.${btoa(JSON.stringify({ sub: profileId, accountId }))}.signature`;

    beforeEach(() => {
        localStorage.clear();
        localStorage.setItem(StorageKeys.userId, 'acct-1');
        localStorage.setItem(StorageKeys.isProfileAdmin, 'true');
        serverVault.addOrUpdateServer({ id: 'server_1793842485331', name: 'Home', url: 'http://home', token: tokenFor('profile-1', 'acct-1'), profileId: 'profile-1', isAdmin: true });
        getUserAccount.mockReset();
        getUserAccount.mockResolvedValue(account);
        getPlaylists.mockClear();
    });

    // Back to client in the admin pages opens /server/<id>, and the profile menu keeps the id on the way to Account settings.
    it("asks for the account's playlists without passing the server id as a profile", async () => {
        render(
            <MemoryRouter initialEntries={['/server/server_1793842485331/account']}>
                <div data-vora-client="">
                    <Routes><Route path="/server/:serverId/account" element={<AccountSettingsPage />} /></Routes>
                </div>
            </MemoryRouter>,
        );

        expect(await screen.findByDisplayValue('andy@example.com')).toBeInTheDocument();
        expect(getPlaylists).toHaveBeenCalledWith('acct-1', undefined, 'server_1793842485331');
        expect(screen.queryByRole('alert')).toBeNull();
        expect(screen.getByText('Import from Plex on server_1793842485331')).toBeInTheDocument();
    });
});
