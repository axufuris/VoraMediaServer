import { describe, it, expect, vi, beforeEach } from 'vitest';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import RequestServersPage from './RequestServersPage';
import type { RequestServerVM } from '../../api/Discovery/requestAdminService';

const mocks = vi.hoisted(() => ({ getServers: vi.fn<(serverId?: string) => Promise<RequestServerVM[]>>() }));

vi.mock('../../api/Discovery/requestAdminService', () => ({
    requestAdminService: { getServers: mocks.getServers, getProviderOptions: vi.fn(), saveServer: vi.fn(), deleteServer: vi.fn() },
}));
vi.mock('../../dialogs', () => ({ useDialog: () => ({ alert: vi.fn(), confirm: vi.fn(), prompt: vi.fn() }) }));

const server: RequestServerVM = {
    id: 'r1', name: 'Movies Radarr', providerId: 'radarr_requester', mediaType: 'Movie', hostname: 'radarr.local', port: 7878, useSsl: false,
    apiKey: 'k', urlBase: '', isDefault: true, is4K: false, isEnabled: true, providesReleaseCalendar: false, providerSettingsJson: '{}',
};

const renderPage = (path: string) => render(
    <MemoryRouter initialEntries={[path]}>
        <Routes>
            <Route path="/admin/requests/servers" element={<RequestServersPage />} />
            <Route path="/admin/server/:serverId/requests/servers" element={<RequestServersPage />} />
        </Routes>
    </MemoryRouter>
);

describe('RequestServersPage', () => {
    beforeEach(() => { mocks.getServers.mockReset(); });

    it('lists the servers of the server in the address', async () => {
        mocks.getServers.mockResolvedValue([server]);
        renderPage('/admin/server/s1/requests/servers');

        expect(await screen.findByText('Movies Radarr')).toBeInTheDocument();
        expect(mocks.getServers).toHaveBeenCalledWith('s1');
    });

    it('says when they cannot be loaded', async () => {
        mocks.getServers.mockRejectedValue(new Error('down'));
        renderPage('/admin/requests/servers');

        const heading = await screen.findByRole('heading', { name: 'Error' });
        fireEvent.click(within(heading.parentElement as HTMLElement).getByRole('button', { name: 'OK' }));

        await waitFor(() => expect(screen.queryByRole('heading', { name: 'Error' })).not.toBeInTheDocument());
    });
});
