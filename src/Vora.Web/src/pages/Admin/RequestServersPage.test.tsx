import { describe, it, expect, vi, beforeEach } from 'vitest';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import RequestServersPage from './RequestServersPage';
import type { RequestProviderVM, RequestServerVM } from '../../api/Discovery/requestAdminService';

const mocks = vi.hoisted(() => ({
    getServers: vi.fn<(serverId?: string) => Promise<RequestServerVM[]>>(),
    getProviders: vi.fn<(serverId?: string) => Promise<RequestProviderVM[]>>(),
    getProviderOptions: vi.fn(),
    saveServer: vi.fn<(server: RequestServerVM) => Promise<void>>(),
}));

vi.mock('../../api/Discovery/requestAdminService', () => ({
    requestAdminService: { getServers: mocks.getServers, getProviders: mocks.getProviders, getProviderOptions: mocks.getProviderOptions, saveServer: mocks.saveServer, deleteServer: vi.fn() },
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
    beforeEach(() => {
        mocks.getServers.mockReset().mockResolvedValue([]);
        mocks.getProviders.mockReset().mockResolvedValue([
            { id: 'radarr_requester', name: 'Radarr', mediaTypes: ['Movie'], defaultPort: 7878 },
            { id: 'shelf_requester', name: 'Shelf', mediaTypes: ['Book', 'Audiobook'], defaultPort: 8787 },
        ]);
        mocks.saveServer.mockReset().mockResolvedValue(undefined);
    });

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

    const openForm = async () => {
        const add = await screen.findByRole('button', { name: 'Add server' });
        await waitFor(() => expect(add).toBeEnabled());
        fireEvent.click(add);
    };
    const provider = () => screen.getByRole('option', { name: /Radarr/ }).closest('select') as HTMLSelectElement;

    it('offers the apps the server can send requests to, and saves the kind of media picked', async () => {
        renderPage('/admin/requests/servers');
        await openForm();

        expect(within(provider()).getAllByRole('option').map(o => o.textContent)).toEqual(['Radarr (Movies)', 'Shelf (Books, Audiobooks)']);
        expect(screen.queryByRole('option', { name: 'Audiobooks' })).not.toBeInTheDocument();

        fireEvent.change(provider(), { target: { value: 'shelf_requester' } });
        fireEvent.change(screen.getByRole('option', { name: 'Audiobooks' }).closest('select') as HTMLSelectElement, { target: { value: 'Audiobook' } });
        fireEvent.submit(provider().closest('form') as HTMLFormElement);

        await waitFor(() => expect(mocks.saveServer).toHaveBeenCalled());
        expect(mocks.saveServer.mock.calls[0][0]).toMatchObject({ providerId: 'shelf_requester', mediaType: 'Audiobook', port: 8787 });
    });

    it('asks a book server for a folder and a profile per format, and saves only what was picked', async () => {
        mocks.getProviderOptions.mockImplementation(({ optionType }: { optionType: string }) => Promise.resolve(optionType === 'rootFolders'
            ? [{ id: '1', name: '/books', mediaTypes: ['EBook'] }, { id: '2', name: '/audio', mediaTypes: ['Audiobook'] }]
            : [{ id: '4', name: 'EPUB', mediaTypes: ['EBook'] }, { id: '5', name: 'M4B', mediaTypes: ['Audiobook'] }]));
        renderPage('/admin/requests/servers');
        await openForm();
        fireEvent.change(provider(), { target: { value: 'shelf_requester' } });
        fireEvent.click(screen.getByRole('button', { name: /Test connection/ }));

        const folder = await screen.findByLabelText('E-book root folder');
        await waitFor(() => expect(within(folder).getAllByRole('option').map(o => o.textContent)).toEqual(['The server’s own default', '/books']));
        fireEvent.change(folder, { target: { value: '/books' } });
        fireEvent.change(screen.getByLabelText('Audiobook quality profile'), { target: { value: '5' } });
        fireEvent.click(screen.getByRole('checkbox', { name: /Let people choose/ }));
        expect(screen.queryByText('4K server')).not.toBeInTheDocument();
        fireEvent.submit(provider().closest('form') as HTMLFormElement);

        await waitFor(() => expect(mocks.saveServer).toHaveBeenCalled());
        expect(JSON.parse(mocks.saveServer.mock.calls[0][0].providerSettingsJson)).toEqual({ searchOnAdd: true, ebookRootFolderPath: '/books', audiobookQualityProfileId: 5, letPersonChoose: true });
    });

    it('keeps a port the admin typed when the app changes', async () => {
        renderPage('/admin/requests/servers');
        await openForm();
        fireEvent.change(screen.getByDisplayValue('7878'), { target: { value: '443' } });
        fireEvent.change(provider(), { target: { value: 'shelf_requester' } });

        expect(screen.getByDisplayValue('443')).toBeInTheDocument();
    });

    it('still offers Radarr and Sonarr for a server too old to list its apps', async () => {
        mocks.getProviders.mockRejectedValue(new Error('404'));
        renderPage('/admin/requests/servers');
        await openForm();

        expect(within(provider()).getAllByRole('option').map(o => o.textContent)).toEqual(['Radarr (Movies)', 'Sonarr (Shows)']);
    });
});
