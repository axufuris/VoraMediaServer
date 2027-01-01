import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { RouterProvider, createMemoryRouter } from 'react-router-dom';
import ExternalConnectionsPage from './ExternalConnectionsPage';
import type { AccessGrant } from '../../api/Users/accessTemplateService';
import type { UserProfileVM } from '../../api/Users/profileService';
import type { UserVM } from '../../api/Users/userService';
import type { ApiKey, ApiScope, CreatedApiKey, SaveApiKey } from '../../api/Integrations/integrationsService';
import type { ConfirmOptions } from '../../dialogs';

const mocks = vi.hoisted(() => {
    const alert = vi.fn<(message: string) => Promise<void>>();
    const confirm = vi.fn<(options: ConfirmOptions) => Promise<boolean>>();
    return {
        getApiKeys: vi.fn<(serverId?: string) => Promise<ApiKey[]>>(),
        getApiScopes: vi.fn<(serverId?: string) => Promise<ApiScope[]>>(),
        createApiKey: vi.fn<(body: SaveApiKey, serverId?: string) => Promise<CreatedApiKey>>(),
        updateApiKey: vi.fn<(id: string, body: SaveApiKey, serverId?: string) => Promise<ApiKey>>(),
        deleteApiKey: vi.fn<(id: string, serverId?: string) => Promise<void>>(),
        replaceApiKey: vi.fn<(id: string, serverId?: string, expiresAt?: string) => Promise<CreatedApiKey>>(),
        downloadApiDescription: vi.fn<(serverId?: string) => Promise<Blob>>(),
        getAllUsers: vi.fn<(serverId?: string) => Promise<UserVM[]>>(),
        userIdForServer: vi.fn<(serverId?: string) => string | null>(),
        profileIdForServer: vi.fn<(serverId?: string) => string | null>(),
        copyText: vi.fn<(text: string) => Promise<boolean>>(),
        alert,
        confirm,
        dialog: { alert, confirm, prompt: vi.fn() }
    };
});

vi.mock('../../api/Integrations/integrationsService', () => ({
    integrationsService: {
        getApiKeys: mocks.getApiKeys,
        getApiScopes: mocks.getApiScopes,
        createApiKey: mocks.createApiKey,
        updateApiKey: mocks.updateApiKey,
        deleteApiKey: mocks.deleteApiKey,
        replaceApiKey: mocks.replaceApiKey,
        downloadApiDescription: mocks.downloadApiDescription
    }
}));
vi.mock('../../api/Users/userService', () => ({ userService: { getAllUsers: mocks.getAllUsers } }));
vi.mock('../../api/client', async importOriginal => ({
    ...(await importOriginal<typeof import('../../api/client')>()),
    userIdForServer: mocks.userIdForServer,
    profileIdForServer: mocks.profileIdForServer
}));
vi.mock('../../api/Discovery/requestAdminService', () => ({ requestAdminService: { getServers: vi.fn() } }));
vi.mock('../../api/System/webhookAdminService', () => ({ webhookAdminService: {} }));
vi.mock('../../utils/copyText', () => ({ copyText: mocks.copyText }));
vi.mock('../../dialogs', () => ({ useDialog: () => mocks.dialog }));

const SECRET = 'vora_' + 'ab'.repeat(32);

const grant: AccessGrant = {
    hasAllLibraryAccess: true, allowedLibraryIds: [], hasAllIptvAccess: true, allowedIptvPlaylistIds: [], canRequestMedia: true,
    requestApproval: 'ServerDefault', enableAiRecommendations: false, canRecordLiveTv: false, dvrStorageQuotaBytes: 0,
    canTimeshiftIptv: false, canAddCustomPodcastFeeds: false, canUseDiscover: true, canUseReleaseCalendar: true, canSearchSubtitles: false, canUseReadAlong: false, canDownloadBookFiles: false, canSaveOffline: false, bestOfflineQuality: 'Original'
};

const profile = (id: string, name: string, isAdmin: boolean): UserProfileVM => ({
    id, name, isAdmin, hasPin: false, allowedMovieRatings: [], allowedTvRatings: [], allowedMusicRatings: [], blockUnratedContent: false,
    hasAllLibraryAccess: true, allowedLibraryIds: [], hasAllIptvAccess: true, allowedIptvPlaylistIds: [], accessSchedules: [],
    canRecordLiveTv: false, canAddCustomPodcastFeeds: false
});

const users: UserVM[] = [
    { ...grant, id: 'u-family', email: 'family@example.com', displayName: 'Family', isAdmin: false, emailNotifyOnRequestAvailable: false, profiles: [profile('p-kids', 'Kids', false), profile('p-family', 'Family', true)] },
    { ...grant, id: 'u-andy', email: 'andy@example.com', displayName: 'Andy', isAdmin: true, emailNotifyOnRequestAvailable: false, profiles: [profile('p-guest', 'Guest', false), profile('p-andy', 'Andy', true)] }
];

const scopes: ApiScope[] = [
    { id: 'activity:read', name: 'Read activity', description: 'What is playing now, on every account.', serverWide: true },
    { id: 'activity:control', name: 'Control playback', description: 'Pause or stop a stream.', serverWide: true },
    { id: 'library:read', name: 'Read libraries', description: 'Browse what this profile can open.', serverWide: false },
    { id: 'library:scan', name: 'Scan libraries', description: 'Start a library scan.', serverWide: true },
    { id: 'requests:read', name: 'Read requests', description: 'See requests.', serverWide: false },
    { id: 'requests:write', name: 'Make requests', description: 'Ask for a title.', serverWide: false }
];

const minutesAgo = (minutes: number) => new Date(Date.now() - minutes * 60_000).toISOString();

const makeKey = (overrides: Partial<ApiKey>): ApiKey => ({
    id: 'k1', name: 'Home Assistant', prefix: 'vora_3fa94c1', scopes: ['activity:read'], allowedNetworks: [],
    profileId: 'p-andy', profileName: 'Andy', accountName: 'Andy', isEnabled: true, createdAt: '2026-12-01T10:00:00Z',
    expiresAt: null, isExpired: false, lastUsedAt: null, lastUsedFrom: null,
    ...overrides
});

const keys = (): ApiKey[] => [
    makeKey({ id: 'k1', lastUsedAt: minutesAgo(3), lastUsedFrom: '192.168.0.20', allowedNetworks: ['192.168.1.0/24', '10.0.0.5'], scopes: ['activity:read', 'library:read'] }),
    makeKey({ id: 'k2', name: 'Old script', prefix: 'vora_77aa001', profileId: 'p-kids', profileName: 'Kids', accountName: 'Family', scopes: ['requests:write'], expiresAt: '2026-01-01T00:00:00Z', isExpired: true })
];

const renderTab = (path = '/admin/external-connections/api-keys') => {
    const router = createMemoryRouter(
        [
            { path: '/admin/external-connections/:tab?', element: <ExternalConnectionsPage /> },
            { path: '/admin/server/:serverId/external-connections/:tab?', element: <ExternalConnectionsPage /> }
        ],
        { initialEntries: [path] }
    );
    render(<RouterProvider router={router} />);
    return router;
};

const keyRow = (name: string) => within(screen.getByRole('list', { name: 'API keys' })).getByRole('listitem', { name });

const openCreate = async () => {
    await screen.findByRole('listitem', { name: 'Home Assistant' });
    await waitFor(() => expect(screen.getByRole('button', { name: 'Create key' })).toBeEnabled());
    fireEvent.click(screen.getByRole('button', { name: 'Create key' }));
    return screen.findByRole('dialog');
};

describe('ExternalConnectionsPage, API Keys tab', () => {
    beforeEach(() => {
        vi.resetAllMocks();
        mocks.getApiKeys.mockResolvedValue(keys());
        mocks.getApiScopes.mockResolvedValue(scopes);
        mocks.getAllUsers.mockResolvedValue(users);
        mocks.userIdForServer.mockReturnValue('u-andy');
        mocks.profileIdForServer.mockReturnValue('p-guest');
        mocks.copyText.mockResolvedValue(true);
        mocks.alert.mockResolvedValue(undefined);
        mocks.confirm.mockResolvedValue(true);
    });

    afterEach(cleanup);

    it('has an API Keys tab beside the others, in the address', async () => {
        renderTab();

        for (const name of ['Incoming Webhooks', 'Outgoing Webhooks', 'API Keys']) {
            expect(screen.getByRole('tab', { name })).toBeInTheDocument();
        }
        expect(screen.getByRole('tab', { name: 'API Keys' })).toHaveAttribute('aria-selected', 'true');
        expect(await screen.findByRole('listitem', { name: 'Home Assistant' })).toBeInTheDocument();
    });

    it('lists each key with its prefix, profile, scopes, networks, last use and expiry', async () => {
        renderTab();

        const first = within(await screen.findByRole('listitem', { name: 'Home Assistant' }));
        expect(first.getByText('vora_3fa94c1…')).toBeInTheDocument();
        expect(first.getByText('Andy (Andy)')).toBeInTheDocument();
        expect(await first.findByText('Read activity')).toBeInTheDocument();
        expect(first.getByText('Read libraries')).toBeInTheDocument();
        expect(first.getByText('192.168.1.0/24, 10.0.0.5')).toBeInTheDocument();
        expect(first.getByText('3 min ago from 192.168.0.20')).toBeInTheDocument();
        expect(first.getByText('Never expires')).toBeInTheDocument();
        expect(first.queryByText('Expired')).not.toBeInTheDocument();

        const second = within(keyRow('Old script'));
        expect(second.getByText('Kids (Family)')).toBeInTheDocument();
        expect(second.getByText('Make requests')).toBeInTheDocument();
        expect(second.getByText('Any address')).toBeInTheDocument();
        expect(second.getByText('Never used')).toBeInTheDocument();
        expect(second.getByText('Expired')).toBeInTheDocument();
        expect(second.getByText(/^Expired /)).toBeInTheDocument();
    });

    it('says how a key is used', async () => {
        renderTab();

        await screen.findByRole('listitem', { name: 'Home Assistant' });
        expect(screen.getByText('X-Api-Key')).toBeInTheDocument();
        expect(screen.getByText(`${window.location.origin}/api/v1/…`)).toBeInTheDocument();
    });

    it('leads to the API documentation', async () => {
        renderTab('/admin/server/s1/external-connections/api-keys');

        expect(await screen.findByRole('link', { name: 'Open the API documentation' })).toHaveAttribute('href', '/admin/server/s1/external-connections/api-docs');
    });

    it('downloads the API description through the service and saves it as a file', async () => {
        const blob = new Blob(['{}'], { type: 'application/json' });
        mocks.downloadApiDescription.mockResolvedValue(blob);
        const createObjectURL = vi.fn<(item: Blob) => string>().mockReturnValue('blob:openapi');
        const revokeObjectURL = vi.fn<(url: string) => void>();
        Object.assign(URL, { createObjectURL, revokeObjectURL });
        const click = vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(() => undefined);
        renderTab('/admin/server/s1/external-connections/api-keys');

        fireEvent.click(await screen.findByRole('button', { name: 'Download the API description (OpenAPI)' }));

        await waitFor(() => expect(click).toHaveBeenCalled());
        expect(mocks.downloadApiDescription).toHaveBeenCalledWith('s1');
        expect(createObjectURL).toHaveBeenCalledWith(blob);
        expect(revokeObjectURL).toHaveBeenCalledWith('blob:openapi');
        click.mockRestore();
    });

    it('creates a key only once a profile is chosen, then shows its secret once', async () => {
        mocks.createApiKey.mockResolvedValue({ key: makeKey({ id: 'k3', name: 'Grafana' }), secret: SECRET });
        renderTab();

        const modal = within(await openCreate());
        expect(modal.getByLabelText(/^Acts as/)).toHaveValue('');
        const save = modal.getByRole('button', { name: 'Create key' });
        expect(save).toBeDisabled();

        fireEvent.change(modal.getByLabelText(/^Name/), { target: { value: '  Grafana ' } });
        fireEvent.click(modal.getByLabelText('Read libraries'));
        fireEvent.click(modal.getByLabelText('Read activity'));
        fireEvent.change(modal.getByLabelText('Allowed networks'), { target: { value: '192.168.1.0/24\n\n 10.0.0.5 \n192.168.1.0/24' } });
        expect(save).toBeDisabled();
        fireEvent.change(modal.getByLabelText(/^Acts as/), { target: { value: 'p-andy' } });
        expect(save).toBeEnabled();
        fireEvent.click(save);

        await waitFor(() => expect(mocks.createApiKey).toHaveBeenCalledWith({
            name: 'Grafana',
            scopes: ['activity:read', 'library:read'],
            allowedNetworks: ['192.168.1.0/24', '10.0.0.5'],
            profileId: 'p-andy',
            isEnabled: true,
            expiresAt: null
        }, undefined));

        await screen.findByRole('heading', { name: 'API key created' });
        const shown = within(screen.getByRole('dialog'));
        expect(shown.getByRole('heading', { name: 'API key created' })).toBeInTheDocument();
        expect(shown.getByDisplayValue(SECRET)).toBeInTheDocument();
        expect(shown.getByText(/You won't see this API key again/)).toBeInTheDocument();

        fireEvent.click(shown.getByRole('button', { name: 'Copy API key' }));
        await waitFor(() => expect(mocks.copyText).toHaveBeenCalledWith(SECRET));
        expect(await shown.findByRole('button', { name: 'API key copied' })).toBeInTheDocument();
        expect(mocks.getApiKeys).toHaveBeenCalledTimes(2);

        fireEvent.click(shown.getByRole('button', { name: 'Done' }));
        await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
        expect(screen.queryByDisplayValue(SECRET)).not.toBeInTheDocument();
    });

    it('sends the profile and the expiry picked', async () => {
        mocks.createApiKey.mockResolvedValue({ key: makeKey({ id: 'k3', name: 'Kids tablet' }), secret: SECRET });
        renderTab();

        const modal = within(await openCreate());
        fireEvent.change(modal.getByLabelText(/^Name/), { target: { value: 'Kids tablet' } });
        fireEvent.change(modal.getByLabelText(/^Acts as/), { target: { value: 'p-kids' } });
        fireEvent.click(modal.getByLabelText('Make requests'));
        fireEvent.click(modal.getByLabelText('On a date'));
        const save = modal.getByRole('button', { name: 'Create key' });
        expect(save).toBeDisabled();
        fireEvent.change(modal.getByLabelText('Expiry date'), { target: { value: '2030-06-15' } });
        fireEvent.click(save);

        await waitFor(() => expect(mocks.createApiKey).toHaveBeenCalled());
        const body = mocks.createApiKey.mock.calls[0][0];
        expect(body.profileId).toBe('p-kids');
        expect(body.scopes).toEqual(['requests:write']);
        expect(body.allowedNetworks).toEqual([]);
        expect(body.expiresAt).toBe(new Date(2030, 5, 15, 23, 59, 59).toISOString());
    });

    it('lists every account\'s profiles, and marks the scopes that reach every account', async () => {
        renderTab();

        const modal = within(await openCreate());
        const picker = modal.getByLabelText(/^Acts as/);
        expect(within(picker).getAllByRole('option').map(option => option.textContent)).toEqual(['Choose a profile…', 'Family (Family)', 'Kids (Family)', 'Andy (Andy)', 'Guest (Andy)']);

        const serverWide = scopes.filter(scope => scope.serverWide).map(scope => scope.name);
        for (const scope of scopes) {
            const row = modal.getByLabelText(scope.name).closest('label') as HTMLElement;
            expect(within(row).queryByText('Every account') !== null).toBe(serverWide.includes(scope.name));
            expect(within(row).getByText(scope.description)).toBeInTheDocument();
        }
        expect(modal.getByText(/a key acting as a child's profile still sees everyone's activity/)).toBeInTheDocument();
    });

    it('shows the reason the server refused a key', async () => {
        mocks.createApiKey.mockRejectedValue(Object.assign(new Error('Bad request'), {
            isAxiosError: true,
            response: { status: 400, data: { error: '"10.0.0.300" is not an address or a range.' } }
        }));
        renderTab();

        const modal = within(await openCreate());
        fireEvent.change(modal.getByLabelText(/^Name/), { target: { value: 'Bad' } });
        fireEvent.change(modal.getByLabelText(/^Acts as/), { target: { value: 'p-kids' } });
        fireEvent.click(modal.getByLabelText('Read activity'));
        fireEvent.click(modal.getByRole('button', { name: 'Create key' }));

        expect(await modal.findByRole('alert')).toHaveTextContent('"10.0.0.300" is not an address or a range.');
        expect(screen.queryByDisplayValue(SECRET)).not.toBeInTheDocument();
    });

    it('edits a key and sends what it already had', async () => {
        mocks.updateApiKey.mockResolvedValue(makeKey({ name: 'Home Assistant 2' }));
        renderTab();

        fireEvent.click(within(await screen.findByRole('listitem', { name: 'Home Assistant' })).getByRole('button', { name: 'Edit Home Assistant' }));
        const modal = within(await screen.findByRole('dialog'));
        expect(modal.getByLabelText('Read activity')).toBeChecked();
        expect(modal.getByLabelText('Allowed networks')).toHaveValue('192.168.1.0/24\n10.0.0.5');
        fireEvent.change(modal.getByLabelText(/^Name/), { target: { value: 'Home Assistant 2' } });
        fireEvent.click(modal.getByRole('button', { name: 'Save' }));

        await waitFor(() => expect(mocks.updateApiKey).toHaveBeenCalledWith('k1', {
            name: 'Home Assistant 2',
            scopes: ['activity:read', 'library:read'],
            allowedNetworks: ['192.168.1.0/24', '10.0.0.5'],
            profileId: 'p-andy',
            isEnabled: true,
            expiresAt: null
        }, undefined));
        await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
    });

    it('deletes a key only after the admin confirms', async () => {
        mocks.confirm.mockResolvedValueOnce(false).mockResolvedValueOnce(true);
        mocks.deleteApiKey.mockResolvedValue(undefined);
        renderTab('/admin/server/s1/external-connections/api-keys');

        const remove = within(await screen.findByRole('listitem', { name: 'Old script' })).getByRole('button', { name: 'Delete Old script' });
        fireEvent.click(remove);
        await waitFor(() => expect(mocks.confirm).toHaveBeenCalledTimes(1));
        expect(mocks.confirm.mock.calls[0][0]).toMatchObject({ title: 'Delete this API key?', tone: 'danger' });
        expect(mocks.deleteApiKey).not.toHaveBeenCalled();

        fireEvent.click(remove);
        await waitFor(() => expect(mocks.deleteApiKey).toHaveBeenCalledWith('k2', 's1'));
        await waitFor(() => expect(mocks.getApiKeys).toHaveBeenCalledTimes(2));
    });

    it('warns when the key acts as a profile on the admin\'s account', async () => {
        renderTab();

        const modal = within(await openCreate());
        expect(modal.queryByText(/This profile is on the admin's account/)).not.toBeInTheDocument();

        fireEvent.change(modal.getByLabelText(/^Acts as/), { target: { value: 'p-guest' } });
        expect(modal.getByText(/This profile is on the admin's account: the key sees every library/)).toBeInTheDocument();
        expect(modal.getByLabelText(/^Acts as/)).toHaveAttribute('aria-describedby', 'api-key-profile-warning');

        fireEvent.change(modal.getByLabelText(/^Acts as/), { target: { value: 'p-kids' } });
        expect(modal.queryByText(/This profile is on the admin's account/)).not.toBeInTheDocument();
    });

    it('warns that requests can show hidden titles when the profile has library or rating limits', async () => {
        const limited: UserVM[] = [
            { ...users[0], profiles: [{ ...profile('p-kids', 'Kids', false), allowedMovieRatings: ['G', 'PG'] }, profile('p-family', 'Family', true)] },
            { ...users[1], hasAllLibraryAccess: false, allowedLibraryIds: ['lib-1'], id: 'u-guest', isAdmin: false, profiles: [profile('p-visitor', 'Visitor', true)] },
            users[1]
        ];
        mocks.getAllUsers.mockResolvedValue(limited);
        renderTab();

        const modal = within(await openCreate());
        const warning = /A request through this key can still show that a title is on the server/;
        fireEvent.change(modal.getByLabelText(/^Acts as/), { target: { value: 'p-kids' } });
        expect(modal.queryByText(warning)).not.toBeInTheDocument();

        fireEvent.click(modal.getByRole('checkbox', { name: 'Make requests' }));
        expect(modal.getByText(warning)).toBeInTheDocument();

        fireEvent.change(modal.getByLabelText(/^Acts as/), { target: { value: 'p-family' } });
        expect(modal.queryByText(warning)).not.toBeInTheDocument();

        fireEvent.change(modal.getByLabelText(/^Acts as/), { target: { value: 'p-visitor' } });
        expect(modal.getByText(warning)).toBeInTheDocument();

        fireEvent.click(modal.getByRole('checkbox', { name: 'Make requests' }));
        expect(modal.queryByText(warning)).not.toBeInTheDocument();
    });

    it('says a reverse proxy has to be named for the allowed networks to see the real address', async () => {
        renderTab();

        const modal = within(await openCreate());
        expect(modal.getByText(/ForwardedHeaders KnownProxies or KnownNetworks/)).toBeInTheDocument();
    });

    it('pauses a key from its edit dialog and marks it paused in the list', async () => {
        mocks.getApiKeys.mockResolvedValue([makeKey({ id: 'k1' }), makeKey({ id: 'k2', name: 'Paused script', isEnabled: false })]);
        mocks.updateApiKey.mockResolvedValue(makeKey({ isEnabled: false }));
        renderTab();

        expect(within(await screen.findByRole('listitem', { name: 'Paused script' })).getByText('Paused')).toBeInTheDocument();
        expect(within(keyRow('Home Assistant')).queryByText('Paused')).not.toBeInTheDocument();

        fireEvent.click(within(keyRow('Home Assistant')).getByRole('button', { name: 'Edit Home Assistant' }));
        const modal = within(await screen.findByRole('dialog'));
        const toggle = modal.getByRole('switch', { name: 'On' });
        expect(toggle).toHaveAttribute('aria-checked', 'true');
        fireEvent.click(toggle);
        fireEvent.click(modal.getByRole('button', { name: 'Save' }));

        await waitFor(() => expect(mocks.updateApiKey).toHaveBeenCalled());
        expect(mocks.updateApiKey.mock.calls[0][1].isEnabled).toBe(false);
    });

    it('replaces a key after the admin confirms and shows the new one once', async () => {
        mocks.confirm.mockResolvedValueOnce(false).mockResolvedValueOnce(true);
        mocks.replaceApiKey.mockResolvedValue({ key: makeKey({ prefix: 'vora_9999999' }), secret: SECRET });
        renderTab('/admin/server/s1/external-connections/api-keys');

        const replace = within(await screen.findByRole('listitem', { name: 'Home Assistant' })).getByRole('button', { name: 'Replace Home Assistant' });
        fireEvent.click(replace);
        await waitFor(() => expect(mocks.confirm).toHaveBeenCalledTimes(1));
        expect(mocks.confirm.mock.calls[0][0]).toMatchObject({ title: 'Replace this API key?', tone: 'danger' });
        expect(mocks.replaceApiKey).not.toHaveBeenCalled();

        fireEvent.click(replace);
        await waitFor(() => expect(mocks.replaceApiKey).toHaveBeenCalledWith('k1', 's1'));
        const shown = within(await screen.findByRole('dialog'));
        expect(shown.getByRole('heading', { name: 'API key replaced' })).toBeInTheDocument();
        expect(shown.getByDisplayValue(SECRET)).toBeInTheDocument();
        expect(shown.getByText(/The old key no longer works/)).toBeInTheDocument();
    });

    it('replaces an expired key with a new expiry in the same step, never bringing the old one back', async () => {
        mocks.replaceApiKey.mockResolvedValue({ key: makeKey({ id: 'k2', name: 'Old script', prefix: 'vora_5555555', expiresAt: '2027-03-01T23:59:59Z' }), secret: SECRET });
        renderTab('/admin/server/s1/external-connections/api-keys');

        fireEvent.click(within(await screen.findByRole('listitem', { name: 'Old script' })).getByRole('button', { name: 'Replace Old script' }));

        const modal = within(await screen.findByRole('dialog'));
        expect(modal.getByRole('heading', { name: 'Replace this expired key?' })).toBeInTheDocument();
        const submit = modal.getByRole('button', { name: 'Replace key' });
        expect(submit).toBeDisabled();
        fireEvent.change(modal.getByLabelText(/^New expiry/), { target: { value: '2020-01-01' } });
        expect(submit).toBeDisabled();

        fireEvent.change(modal.getByLabelText(/^New expiry/), { target: { value: '2099-03-01' } });
        fireEvent.click(submit);

        await waitFor(() => expect(mocks.replaceApiKey).toHaveBeenCalledTimes(1));
        const [id, serverId, expiresAt] = mocks.replaceApiKey.mock.calls[0];
        expect(id).toBe('k2');
        expect(serverId).toBe('s1');
        expect(new Date(expiresAt ?? '').getFullYear()).toBe(2099);
        expect(mocks.confirm).not.toHaveBeenCalled();
        expect(mocks.updateApiKey).not.toHaveBeenCalled();
        await screen.findByRole('heading', { name: 'API key replaced' });
        const shown = within(screen.getByRole('dialog'));
        expect(shown.getByRole('heading', { name: 'API key replaced' })).toBeInTheDocument();
        expect(shown.getByDisplayValue(SECRET)).toBeInTheDocument();
    });

    it("says a key ignores its profile's access hours", async () => {
        const scheduled: UserVM[] = [
            { ...users[0], profiles: [{ ...profile('p-kids', 'Kids', false), accessSchedules: [{ dayOfWeek: 1, startTime: '07:00', endTime: '19:00' }] }, profile('p-family', 'Family', true)] },
            users[1]
        ];
        mocks.getAllUsers.mockResolvedValue(scheduled);
        renderTab();

        const modal = within(await openCreate());
        const note = /This profile has allowed hours/;
        fireEvent.change(modal.getByLabelText(/^Acts as/), { target: { value: 'p-kids' } });
        expect(modal.getByText(note)).toBeInTheDocument();

        fireEvent.change(modal.getByLabelText(/^Acts as/), { target: { value: 'p-family' } });
        expect(modal.queryByText(note)).not.toBeInTheDocument();
    });

    it('fills its buttons on keyboard focus instead of drawing a ring', async () => {
        renderTab();

        const row = within(await screen.findByRole('listitem', { name: 'Home Assistant' }));
        for (const button of [row.getByRole('button', { name: 'Edit Home Assistant' }), row.getByRole('button', { name: 'Replace Home Assistant' }), row.getByRole('button', { name: 'Delete Home Assistant' })]) {
            expect(button.className).toContain('vora-focus-fill');
        }
        expect(screen.getByRole('tab', { name: 'API Keys' }).className).toContain('vora-focus-fill');
    });
});
