import { describe, it, expect, vi, beforeEach } from 'vitest';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { AxiosError, AxiosHeaders } from 'axios';
import { MemoryRouter } from 'react-router-dom';
import RequestsPage from './RequestsPage';
import type { MediaRequestVM, RequestServerVM } from '../../api/Discovery/requestAdminService';

const api = vi.hoisted(() => ({
    getRequests: vi.fn<() => Promise<MediaRequestVM[]>>(),
    getServers: vi.fn<() => Promise<RequestServerVM[]>>(),
    getProviderOptions: vi.fn(),
    getProgress: vi.fn(),
    approveRequest: vi.fn<(id: string) => Promise<void>>(),
    deleteRequest: vi.fn(),
    alert: vi.fn<(message: string) => Promise<void>>(),
    confirm: vi.fn(),
}));

vi.mock('../../api/Discovery/requestAdminService', () => ({
    requestAdminService: {
        getRequests: () => api.getRequests(),
        getServers: () => api.getServers(),
        getProviderOptions: () => api.getProviderOptions(),
        getProgress: () => api.getProgress(),
        approveRequest: (id: string) => api.approveRequest(id),
        deleteRequest: () => api.deleteRequest(),
    },
}));
vi.mock('../../dialogs', () => ({
    useDialog: () => ({ alert: (message: string) => api.alert(message), confirm: () => api.confirm(), prompt: () => Promise.resolve(null) }),
}));

const request = (id: string, title: string, type: string, status = 0): MediaRequestVM => ({
    id,
    providerId: 'tmdb_discovery',
    externalId: id,
    type,
    title,
    status,
    createdAt: '2026-11-15T22:57:00Z',
    autoApproved: false,
    approvalReasons: [],
    approvalMessages: [],
    missingEpisodes: null,
    missingSeasons: null,
    requesters: [{ profileId: 'p1', requestedAt: '2026-11-15T22:57:00Z', profile: { name: 'Andy' } }],
});

const server = (name: string, mediaType: string): RequestServerVM => ({
    id: `server-${name}`, name, providerId: name.toLowerCase(), mediaType, hostname: '', port: 7878, useSsl: false, apiKey: '', urlBase: '',
    isDefault: true, is4K: false, providesReleaseCalendar: false, providerSettingsJson: '{}', isEnabled: true,
});

const renderPage = () => render(<MemoryRouter><RequestsPage /></MemoryRouter>);

const typeTab = (name: RegExp) => screen.getByRole('tab', { name });
const statusPill = (name: RegExp) => screen.getByRole('button', { name });

beforeEach(() => {
    api.getRequests.mockReset().mockResolvedValue([
        request('1', 'The Godfather', 'Movie'),
        request('2', 'Hexed', 'Movie'),
        request('3', 'Dune: Part Three', 'Movie', 3),
        request('4', 'MobLand', 'TvShow'),
    ]);
    api.getServers.mockReset().mockResolvedValue([server('Radarr', 'Movie'), server('Sonarr', 'TvShow')]);
    api.getProviderOptions.mockReset().mockResolvedValue([]);
    api.approveRequest.mockReset().mockResolvedValue(undefined);
    api.getProgress.mockReset().mockResolvedValue({ stage: 'Downloading', percent: 40 });
    api.deleteRequest.mockReset().mockResolvedValue(undefined);
    api.alert.mockReset().mockResolvedValue(undefined);
    api.confirm.mockReset().mockResolvedValue(true);
});

const names = (role: 'tab' | 'heading') => screen.getAllByRole(role).map(element => element.textContent);
const groupNames = () => screen.queryAllByRole('heading', { level: 2 }).map(element => element.textContent);

describe('book requests in the queue', () => {
    it('puts a book server’s two formats on their own tabs and shows how far a sent one has got', async () => {
        api.getRequests.mockResolvedValue([{ ...request('hc:1', 'The Paper Lighthouse', 'EBook', 3), author: 'Ada Example', bothFormats: true }, request('hc:2', 'Another Book', 'Audiobook')]);
        api.getServers.mockResolvedValue([server('Chaptarr', 'Book')]);
        renderPage();
        await screen.findByText('Another Book');

        expect(names('tab')).toEqual(['All(1)', 'E-books(0)', 'Audiobooks(1)']);
        fireEvent.click(statusPill(/Processing/));
        expect(await screen.findByText('Downloading 40%')).toBeInTheDocument();
        expect(screen.getByText('Ada Example · E-book and audiobook')).toBeInTheDocument();
    });

    it('offers only the quality profiles of the format, and passes on why a book couldn’t be sent', async () => {
        api.getRequests.mockResolvedValue([request('hc:2', 'Another Book', 'Audiobook')]);
        api.getServers.mockResolvedValue([{ ...server('Chaptarr', 'Book'), hostname: 'books.test', apiKey: 'k', providerSettingsJson: '{"audiobookQualityProfileId":5}' }]);
        api.getProviderOptions.mockResolvedValue([{ id: '4', name: 'EPUB', mediaTypes: ['EBook'] }, { id: '5', name: 'M4B', mediaTypes: ['Audiobook'] }]);
        api.approveRequest.mockRejectedValue(new AxiosError('400', undefined, undefined, undefined, { data: { message: 'Pick a root folder first.' }, status: 400, statusText: '', headers: {}, config: { headers: new AxiosHeaders() } }));
        renderPage();

        expect(await screen.findByRole('option', { name: 'M4B' })).toBeInTheDocument();
        expect(screen.queryByRole('option', { name: 'EPUB' })).not.toBeInTheDocument();
        fireEvent.click(screen.getByRole('button', { name: 'Approve' }));
        await waitFor(() => expect(api.alert).toHaveBeenCalledWith('Pick a root folder first.'));
    });
});

describe('the request queue', () => {
    it('opens on All, with every type under its own heading', async () => {
        renderPage();
        await screen.findByText('The Godfather');

        expect(names('tab')).toEqual(['All(3)', 'Movies(2)', 'Shows(1)']);
        expect(typeTab(/All/)).toHaveAttribute('aria-selected', 'true');
        expect(groupNames()).toEqual(['Movies (2)', 'Shows (1)']);
        expect(within(screen.getByRole('region', { name: 'Movies' })).getByText('Hexed')).toBeInTheDocument();
        expect(within(screen.getByRole('region', { name: 'Shows' })).getByText('MobLand')).toBeInTheDocument();
        expect(statusPill(/Pending/)).toHaveTextContent('(3)');
    });

    it('leaves out the heading of a type with nothing in the status on show', async () => {
        renderPage();
        await screen.findByText('The Godfather');

        fireEvent.click(statusPill(/Processing/));

        expect(groupNames()).toEqual(['Movies (1)']);
        expect(screen.getByText('Dune: Part Three')).toBeInTheDocument();
    });

    it('shows only the requests of the type whose tab is open, without a heading', async () => {
        renderPage();
        await screen.findByText('The Godfather');

        fireEvent.click(typeTab(/Shows/));

        expect(screen.getByText('MobLand')).toBeInTheDocument();
        expect(screen.queryByText('The Godfather')).not.toBeInTheDocument();
        expect(groupNames()).toEqual([]);
        expect(statusPill(/Pending/)).toHaveTextContent('(1)');
        expect(statusPill(/Processing/)).toHaveTextContent('(0)');
    });

    it('gives a new type its tab and group once a server takes it', async () => {
        api.getRequests.mockResolvedValue([request('5', 'Saga', 'Comic'), request('6', 'Dune', 'Audiobook'), request('1', 'The Godfather', 'Movie')]);
        api.getServers.mockResolvedValue([server('Comics', 'Comic'), server('Listen', 'Audiobook'), server('Read', 'Book'), server('Radarr', 'Movie')]);
        renderPage();
        await screen.findByText('Saga');

        expect(names('tab')).toEqual(['All(3)', 'Movies(1)', 'E-books(0)', 'Audiobooks(1)', 'Comics(1)']);
        expect(groupNames()).toEqual(['Movies (1)', 'Audiobooks (1)', 'Comics (1)']);

        fireEvent.click(typeTab(/Comics/));

        expect(screen.getByText('Saga')).toBeInTheDocument();
        expect(screen.queryByText('Dune')).not.toBeInTheDocument();
    });

    it('has no tab for a type nobody can request, unless requests for it are left', async () => {
        api.getRequests.mockResolvedValue([request('4', 'MobLand', 'TvShow', 4)]);
        api.getServers.mockResolvedValue([server('Radarr', 'Movie'), { ...server('Comics', 'Comic'), isEnabled: false }]);
        renderPage();

        await screen.findByRole('tab', { name: /Movies/ });
        expect(names('tab')).toEqual(['All(0)', 'Movies(0)', 'Shows(0)']);
    });

    it('names the server a request was sent to', async () => {
        api.getRequests.mockResolvedValue([{ ...request('3', 'Dune: Part Three', 'Movie', 3), assignedServerName: 'Movies 4K' }, request('7', 'Hexed', 'Movie', 3)]);
        renderPage();
        await screen.findByRole('tab', { name: /Movies/ });
        fireEvent.click(statusPill(/Processing/));

        expect(await screen.findByText('Sent to Movies 4K')).toBeInTheDocument();
        expect(screen.getByText('Sent to a request server')).toBeInTheDocument();
    });

    it('offers each request the qualities of its own server when two servers run the same app', async () => {
        const shelf = (name: string, mediaType: string): RequestServerVM => ({ ...server(name, mediaType), providerId: 'shelf', hostname: name, apiKey: 'k' });
        api.getRequests.mockResolvedValue([request('5', 'Dune', 'Book'), request('6', 'Emma', 'Audiobook')]);
        api.getServers.mockResolvedValue([shelf('read', 'Book'), shelf('listen', 'Audiobook')]);
        api.getProviderOptions.mockResolvedValueOnce([{ id: '1', name: 'EPUB' }]).mockResolvedValueOnce([{ id: '2', name: 'M4B' }]);
        renderPage();

        await screen.findByRole('option', { name: 'EPUB' });
        expect(within(screen.getByRole('region', { name: 'Audiobooks' })).getAllByRole('option').map(o => o.textContent)).toEqual(['The server’s own choice', 'M4B']);
    });

    it('stays on the tab it was left on when an approval reloads the page', async () => {
        renderPage();
        await screen.findByText('The Godfather');
        fireEvent.click(typeTab(/Shows/));

        api.getRequests.mockResolvedValue([request('4', 'MobLand', 'TvShow', 3), request('1', 'The Godfather', 'Movie')]);
        fireEvent.click(screen.getByRole('button', { name: 'Approve' }));

        await waitFor(() => expect(api.approveRequest).toHaveBeenCalledWith('4'));
        await waitFor(() => expect(typeTab(/Shows/)).toHaveTextContent('(0)'));
        expect(typeTab(/Shows/)).toHaveAttribute('aria-selected', 'true');
    });
});

describe('approving a request', () => {
    it('says it was approved and sent, naming the title and the server it went to', async () => {
        renderPage();
        await screen.findByText('The Godfather');

        fireEvent.click(within(screen.getByText('The Godfather').closest('.vora-card') as HTMLElement).getByRole('button', { name: 'Approve' }));

        const toast = await screen.findByRole('status');
        await waitFor(() => expect(toast).toHaveTextContent('Approved "The Godfather" and sent to Radarr.'));
        expect(api.approveRequest).toHaveBeenCalledWith('1');
        expect(api.alert).not.toHaveBeenCalled();
    });

    it('names Sonarr for a show', async () => {
        renderPage();
        await screen.findByText('The Godfather');
        fireEvent.click(typeTab(/Shows/));
        await screen.findByText('MobLand');

        fireEvent.click(screen.getByRole('button', { name: 'Approve' }));

        await waitFor(() => expect(screen.getByRole('status')).toHaveTextContent('Approved "MobLand" and sent to Sonarr.'));
    });

    it('says only that it was sent when no default server is configured for the type', async () => {
        api.getServers.mockResolvedValue([]);
        renderPage();
        await screen.findByText('The Godfather');

        fireEvent.click(within(screen.getByText('The Godfather').closest('.vora-card') as HTMLElement).getByRole('button', { name: 'Approve' }));

        await waitFor(() => expect(screen.getByRole('status')).toHaveTextContent('Approved "The Godfather" and sent.'));
    });

    it('shows no success message when sending fails, and says so in an alert', async () => {
        api.approveRequest.mockRejectedValue(new Error('bad gateway'));
        renderPage();
        await screen.findByText('The Godfather');

        fireEvent.click(within(screen.getByText('The Godfather').closest('.vora-card') as HTMLElement).getByRole('button', { name: 'Approve' }));

        await waitFor(() => expect(api.alert).toHaveBeenCalledWith('Failed to send request to the provider. Check your server settings!'));
        expect(screen.getByRole('status')).toBeEmptyDOMElement();
    });
});
