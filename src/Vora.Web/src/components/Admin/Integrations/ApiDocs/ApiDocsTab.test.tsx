import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { RouterProvider, createMemoryRouter } from 'react-router-dom';
import type { ApiDescription } from '../../../../api/Integrations/apiDescription';
import type { ApiScope } from '../../../../api/Integrations/integrationsService';
import ExternalConnectionsPage from '../../../../pages/Admin/ExternalConnectionsPage';
import { DESCRIPTION } from './testDescription';

const mocks = vi.hoisted(() => ({
    getApiDescription: vi.fn<(serverId?: string) => Promise<ApiDescription>>(),
    getApiScopes: vi.fn<(serverId?: string) => Promise<ApiScope[]>>(),
    copyText: vi.fn<(text: string) => Promise<boolean>>(),
    dialog: { alert: vi.fn(), confirm: vi.fn(), prompt: vi.fn() },
}));

vi.mock('../../../../api/Integrations/integrationsService', () => ({
    integrationsService: { getApiDescription: mocks.getApiDescription, getApiScopes: mocks.getApiScopes },
}));
vi.mock('../../../../api/System/webhookAdminService', () => ({ webhookAdminService: {} }));
vi.mock('../../../../utils/copyText', () => ({ copyText: mocks.copyText }));
vi.mock('../../../../dialogs', () => ({ useDialog: () => mocks.dialog }));

const SCOPES: ApiScope[] = [
    { id: 'library:read', name: 'Read libraries', description: 'Libraries and their titles.', serverWide: false },
    { id: 'watched:write', name: 'Mark watched', description: 'Mark titles watched.', serverWide: false },
    { id: 'requests:write', name: 'Make requests', description: 'Request a title.', serverWide: true },
];

const open = (path = '/admin/external-connections/api-docs') => {
    const router = createMemoryRouter([
        { path: '/admin/external-connections/:tab?', element: <ExternalConnectionsPage /> },
        { path: '/admin/server/:serverId/external-connections/:tab?', element: <ExternalConnectionsPage /> },
    ], { initialEntries: [path] });
    render(<RouterProvider router={router} />);
    return router;
};

describe('API documentation', () => {
    beforeEach(() => {
        vi.resetAllMocks();
        mocks.getApiDescription.mockResolvedValue(DESCRIPTION);
        mocks.getApiScopes.mockResolvedValue(SCOPES);
        mocks.copyText.mockResolvedValue(true);
        Element.prototype.scrollIntoView = vi.fn();
    });

    afterEach(cleanup);

    it('opens on how to start and lists every call in its group', async () => {
        open();

        expect(await screen.findByRole('heading', { name: 'Getting started' })).toBeInTheDocument();
        expect(screen.getByRole('link', { name: 'Go to API Keys' })).toHaveAttribute('href', '/admin/external-connections/api-keys');
        const list = within(screen.getByRole('navigation', { name: 'API calls' }));
        expect(within(list.getByRole('region', { name: 'Libraries' })).getAllByRole('link')).toHaveLength(3);
        expect(within(list.getByRole('region', { name: 'Requests' })).getAllByRole('link')).toHaveLength(1);
        expect(list.getByRole('status')).toHaveTextContent('4 calls');
    });

    it('shows what a call needs, what to send, what can happen and an example', async () => {
        const router = open();

        fireEvent.click(await screen.findByRole('link', { name: /List a library's titles/ }));

        expect(router.state.location.search).toBe('?call=ListTitles');
        const heading = await screen.findByRole('heading', { name: "List a library's titles" });
        await waitFor(() => expect(heading).toHaveFocus());
        const details = within(screen.getByRole('region', { name: "List a library's titles" }));
        expect(details.getByText('Read libraries')).toBeInTheDocument();
        expect(within(details.getByRole('list', { name: 'What to send' })).getByText('Required')).toBeInTheDocument();
        expect(details.getByText('No library has that id.')).toBeInTheDocument();
        expect(details.queryByText('No key was sent.')).not.toBeInTheDocument();
        expect(details.getByText(`curl -H "X-Api-Key: YOUR_KEY" "${window.location.origin}/api/v1/libraries/abc/items?limit=25"`)).toBeInTheDocument();
        expect(details.getByText(/"title": "Dune"/)).toBeInTheDocument();
        expect(details.getByRole('list', { name: 'What items holds' })).toBeInTheDocument();
        expect(details.queryByRole('list', { name: 'What show holds' })).not.toBeInTheDocument();

        fireEvent.click(details.getByRole('button', { name: 'Show what show holds (2)' }));

        expect(details.getByRole('list', { name: 'What show holds' })).toBeInTheDocument();
    });

    it('copies the example call', async () => {
        open('/admin/external-connections/api-docs?call=MarkWatched');

        fireEvent.click(await screen.findByRole('button', { name: 'Call: copy' }));

        await waitFor(() => expect(mocks.copyText).toHaveBeenCalledWith(`curl -X POST -H "X-Api-Key: YOUR_KEY" "${window.location.origin}/api/v1/items/xyz/watched"`));
        expect(await screen.findByRole('button', { name: 'Call: copied' })).toBeInTheDocument();
    });

    it('narrows the list by words and by permission', async () => {
        open();
        const list = within(await screen.findByRole('navigation', { name: 'API calls' }));

        fireEvent.change(list.getByRole('searchbox', { name: 'Search the API' }), { target: { value: 'request' } });
        expect(list.getByRole('status')).toHaveTextContent('1 call');
        expect(list.queryByRole('link', { name: /Mark a title watched/ })).not.toBeInTheDocument();

        fireEvent.change(list.getByRole('combobox', { name: 'Permission' }), { target: { value: 'library:read' } });
        expect(list.getByText('Nothing matches. Try another word or permission.')).toBeInTheDocument();
    });

    it('reads the description of the server being managed', async () => {
        open('/admin/server/s1/external-connections/api-docs?call=start');

        expect(await screen.findByRole('link', { name: 'Go to API Keys' })).toHaveAttribute('href', '/admin/server/s1/external-connections/api-keys');
        expect(mocks.getApiDescription).toHaveBeenCalledWith('s1');
        expect(screen.getByRole('link', { name: 'All calls' })).toHaveAttribute('href', '/admin/server/s1/external-connections/api-docs');
    });

    it('offers another try when the description does not load', async () => {
        mocks.getApiDescription.mockRejectedValueOnce(new Error('offline'));
        open();

        fireEvent.click(await screen.findByRole('button', { name: 'Try again' }));

        expect(await screen.findByRole('heading', { name: 'Getting started' })).toBeInTheDocument();
    });
});
