import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { RouterProvider, createMemoryRouter, useLocation } from 'react-router-dom';
import ExternalConnectionsPage from './ExternalConnectionsPage';
import type { WebhookConnectionVM, WebhookDeliveryVM, WebhookTemplateVM } from '../../api/System/webhookAdminService';
import { allTemplates, makeConnection } from '../../test/webhookFixtures';

const mocks = vi.hoisted(() => {
    const alert = vi.fn();
    return {
        getProviders: vi.fn<(serverId?: string) => Promise<WebhookTemplateVM[]>>(),
        getConnections: vi.fn<(serverId?: string) => Promise<WebhookConnectionVM[]>>(),
        getDeliveries: vi.fn<(limit?: number, connectionId?: string, serverId?: string) => Promise<WebhookDeliveryVM[]>>(),
        alert,
        dialog: { alert, confirm: vi.fn(), prompt: vi.fn() },
    };
});

vi.mock('../../api/System/webhookAdminService', () => ({
    webhookAdminService: { getProviders: mocks.getProviders, getConnections: mocks.getConnections, getDeliveries: mocks.getDeliveries },
}));
vi.mock('../../dialogs', () => ({ useDialog: () => mocks.dialog }));

const Where = () => <div data-testid="where">{useLocation().pathname}</div>;

const HubWithLocation = () => (
    <>
        <ExternalConnectionsPage />
        <Where />
    </>
);

const renderHub = (path: string) => {
    const router = createMemoryRouter(
        [
            { path: '/admin/external-connections/:tab?', element: <HubWithLocation /> },
            { path: '/admin/server/:serverId/external-connections/:tab?', element: <HubWithLocation /> },
        ],
        { initialEntries: [path] }
    );
    render(<RouterProvider router={router} />);
    return router;
};

const tabButton = (name: string) => screen.getByRole('tab', { name });
const isActive = (name: string) => tabButton(name).getAttribute('aria-selected') === 'true';
const location = () => screen.getByTestId('where').textContent;

describe('ExternalConnectionsPage', () => {
    beforeEach(() => {
        vi.resetAllMocks();
        mocks.getProviders.mockResolvedValue(allTemplates());
        mocks.getConnections.mockResolvedValue([makeConnection({ id: 'c1', name: 'Movies 4K' })]);
        mocks.getDeliveries.mockResolvedValue([]);
        mocks.alert.mockResolvedValue(undefined);
    });

    afterEach(cleanup);

    it('has a tab for each direction and one for API keys, and opens on Incoming Webhooks', async () => {
        renderHub('/admin/external-connections');

        expect(screen.getByRole('heading', { level: 1, name: 'Webhooks & API Keys' })).toBeInTheDocument();
        expect(screen.getAllByRole('tab', { name: /^(Incoming Webhooks|Outgoing Webhooks|API Keys)$/ })).toHaveLength(3);
        expect(isActive('Incoming Webhooks')).toBe(true);
        expect(await screen.findByRole('button', { name: /^Movies 4K/ })).toBeInTheDocument();
        expect(location()).toBe('/admin/external-connections');
    });

    it.each([
        ['/admin/external-connections/webhooks', '/admin/external-connections'],
        ['/admin/external-connections/nope', '/admin/external-connections'],
        ['/admin/server/s1/external-connections/nope', '/admin/server/s1/external-connections'],
    ])('sends %s to %s, by replacing the address', async (from, to) => {
        const router = renderHub(from);

        await waitFor(() => expect(location()).toBe(to));
        expect(router.state.historyAction).toBe('REPLACE');
        expect(await screen.findByText(/These are incoming webhooks/)).toBeInTheDocument();
    });

    it('changes the address when a tab is clicked, and Back returns to the one that was open', async () => {
        const router = renderHub('/admin/external-connections');
        await screen.findByText(/These are incoming webhooks/);

        fireEvent.click(tabButton('Outgoing Webhooks'));

        expect(location()).toBe('/admin/external-connections/outgoing-webhooks');
        expect(router.state.historyAction).toBe('PUSH');
        expect(isActive('Outgoing Webhooks')).toBe(true);
        expect(screen.queryByText(/These are incoming webhooks/)).not.toBeInTheDocument();

        await router.navigate(-1);

        await waitFor(() => expect(location()).toBe('/admin/external-connections'));
        expect(await screen.findByText(/These are incoming webhooks/)).toBeInTheDocument();
    });

    it('asks the server in the address for everything', async () => {
        renderHub('/admin/server/s1/external-connections');

        await waitFor(() => expect(mocks.getConnections).toHaveBeenCalledWith('s1'));
        expect(mocks.getProviders).toHaveBeenCalledWith('s1');
        expect(mocks.getDeliveries).toHaveBeenCalledWith(100, undefined, 's1');
    });
});
