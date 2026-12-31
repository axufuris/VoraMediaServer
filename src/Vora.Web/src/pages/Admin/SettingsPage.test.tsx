import { describe, it, expect, vi, afterEach } from 'vitest';
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter, Route, Routes, useLocation } from 'react-router-dom';
import SettingsPage from './SettingsPage';

const mocks = vi.hoisted(() => ({ getServerSettings: vi.fn(), updateServerSettings: vi.fn(), addOrUpdateServer: vi.fn() }));

vi.mock('../../api/System/systemSettingsAdminService', () => ({
    systemSettingsAdminService: { getHardware: () => Promise.resolve(null), getServerSettings: mocks.getServerSettings, updateServerSettings: mocks.updateServerSettings },
}));
vi.mock('../../utils/serverVault', () => ({ serverVault: { getServer: (id: string) => ({ id, name: 'Old name' }), getActiveServer: () => ({ id: 'home', name: 'Old name' }), addOrUpdateServer: mocks.addOrUpdateServer } }));
vi.mock('../../components/Admin/Settings/Server/GeneralSettings', () => ({
    default: ({ settings, patch }: { settings: { serverName: string }; patch: (changes: { serverName: string }) => void }) => (
        <input aria-label="Server name" value={settings.serverName} onChange={e => patch({ serverName: e.target.value })} />
    ),
}));
vi.mock('../../components/Admin/Settings/Server/PlaybackSettings', () => ({ default: () => <p>Playback content</p> }));
vi.mock('../../components/Admin/Settings/RemoteAccessTab', () => ({ default: () => <p>Remote Access content</p> }));
vi.mock('../../components/Admin/Settings/EmailTab', () => ({ default: () => <p>Email content</p> }));
vi.mock('../../components/Admin/Settings/StorageTab', () => ({ default: () => <p>Storage content</p> }));
vi.mock('../../components/Admin/Settings/ServerUpdateCard', () => ({ default: () => null }));

const Where = () => <div data-testid="where">{useLocation().pathname}</div>;

const renderPage = (path = '/admin/settings') => {
    mocks.getServerSettings.mockResolvedValue({ serverName: 'Vora QA' });
    mocks.updateServerSettings.mockImplementation((settings: object) => Promise.resolve(settings));
    return render(
        <MemoryRouter initialEntries={[path]}>
            <Routes>
                <Route path="/admin/settings/:tab?" element={<><SettingsPage /><Where /></>} />
                <Route path="/admin/server/:serverId/settings/:tab?" element={<><SettingsPage /><Where /></>} />
            </Routes>
        </MemoryRouter>
    );
};

const where = () => screen.getByTestId('where').textContent;

describe('Settings', () => {
    afterEach(() => { cleanup(); vi.clearAllMocks(); });

    it('has five tabs and opens on General, with the way into the setup guide', async () => {
        renderPage();

        expect(screen.getAllByRole('tab').map(tab => tab.textContent)).toEqual(['General', 'Playback', 'Remote Access', 'Email', 'Storage']);
        expect(await screen.findByLabelText('Server name')).toHaveValue('Vora QA');
        expect(screen.getByRole('link', { name: 'Run setup guide' })).toHaveAttribute('href', '/admin/setup');
    });

    it('keeps the open tab in the address', () => {
        renderPage('/admin/server/s1/settings');

        fireEvent.click(screen.getByRole('tab', { name: 'Email' }));

        expect(where()).toBe('/admin/server/s1/settings/email');
        expect(screen.getByText('Email content')).toBeInTheDocument();
    });

    it.each([
        ['/admin/settings?tab=storage', '/admin/settings/storage'],
        ['/admin/settings?tab=core', '/admin/settings'],
        ['/admin/server/s1/settings?tab=email', '/admin/server/s1/settings/email'],
        ['/admin/settings/general', '/admin/settings'],
        ['/admin/settings/nope', '/admin/settings'],
    ])('sends %s to %s', (from, to) => {
        renderPage(from);

        expect(where()).toBe(to);
    });

    it('keeps what was typed while another tab is open, and saves only once', async () => {
        renderPage();
        fireEvent.change(await screen.findByLabelText('Server name'), { target: { value: 'Attic' } });
        fireEvent.click(screen.getByRole('tab', { name: 'Playback' }));
        fireEvent.click(screen.getByRole('tab', { name: 'General' }));

        expect(screen.getByLabelText('Server name')).toHaveValue('Attic');
        fireEvent.click(screen.getByRole('button', { name: 'Save changes' }));

        await waitFor(() => expect(mocks.updateServerSettings).toHaveBeenCalledOnce());
        await waitFor(() => expect(mocks.addOrUpdateServer).toHaveBeenCalledWith(expect.objectContaining({ id: 'home', name: 'Attic' })));
    });
});
