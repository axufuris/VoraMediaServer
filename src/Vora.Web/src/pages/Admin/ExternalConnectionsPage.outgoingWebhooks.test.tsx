import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { RouterProvider, createMemoryRouter } from 'react-router-dom';
import ExternalConnectionsPage from './ExternalConnectionsPage';
import type {
    CreatedOutgoingWebhook,
    OutgoingWebhook,
    OutgoingWebhookDelivery,
    OutgoingWebhookEvent,
    OutgoingWebhookSecret,
    SaveOutgoingWebhook
} from '../../api/Integrations/integrationsService';
import type { ConfirmOptions } from '../../dialogs';

const mocks = vi.hoisted(() => {
    const alert = vi.fn<(message: string) => Promise<void>>();
    const confirm = vi.fn<(options: ConfirmOptions) => Promise<boolean>>();
    return {
        getWebhooks: vi.fn<(serverId?: string) => Promise<OutgoingWebhook[]>>(),
        getWebhookEvents: vi.fn<(serverId?: string) => Promise<OutgoingWebhookEvent[]>>(),
        createWebhook: vi.fn<(body: SaveOutgoingWebhook, serverId?: string) => Promise<CreatedOutgoingWebhook>>(),
        updateWebhook: vi.fn<(id: string, body: SaveOutgoingWebhook, serverId?: string) => Promise<OutgoingWebhook>>(),
        regenerateWebhookSecret: vi.fn<(id: string, serverId?: string) => Promise<OutgoingWebhookSecret>>(),
        deleteWebhook: vi.fn<(id: string, serverId?: string) => Promise<void>>(),
        testWebhook: vi.fn<(id: string, serverId?: string) => Promise<OutgoingWebhookDelivery>>(),
        getDeliveries: vi.fn<(webhookId?: string, limit?: number, serverId?: string) => Promise<OutgoingWebhookDelivery[]>>(),
        copyText: vi.fn<(text: string) => Promise<boolean>>(),
        alert,
        confirm,
        dialog: { alert, confirm, prompt: vi.fn() }
    };
});

vi.mock('../../api/Integrations/integrationsService', () => ({
    integrationsService: {
        getWebhooks: mocks.getWebhooks,
        getWebhookEvents: mocks.getWebhookEvents,
        createWebhook: mocks.createWebhook,
        updateWebhook: mocks.updateWebhook,
        regenerateWebhookSecret: mocks.regenerateWebhookSecret,
        deleteWebhook: mocks.deleteWebhook,
        testWebhook: mocks.testWebhook,
        getDeliveries: mocks.getDeliveries
    }
}));
vi.mock('../../api/Discovery/requestAdminService', () => ({ requestAdminService: { getServers: vi.fn() } }));
vi.mock('../../api/System/webhookAdminService', () => ({ webhookAdminService: {} }));
vi.mock('../../utils/copyText', () => ({ copyText: mocks.copyText }));
vi.mock('../../dialogs', () => ({ useDialog: () => mocks.dialog }));

const SECRET = 'whsec-for-tests';

const events: OutgoingWebhookEvent[] = [
    { id: 'playback.started', name: 'Playback started', description: 'Someone pressed play.', group: 'Playback' },
    { id: 'playback.paused', name: 'Playback paused', description: 'A stream was paused.', group: 'Playback' },
    { id: 'playback.resumed', name: 'Playback resumed', description: 'A paused stream carried on.', group: 'Playback' },
    { id: 'playback.stopped', name: 'Playback stopped', description: 'A stream ended.', group: 'Playback' },
    { id: 'library.item_added', name: 'Title added', description: 'A new title is in a library.', group: 'Library' },
    { id: 'library.scan_finished', name: 'Scan finished', description: 'A library scan ended.', group: 'Library' },
    { id: 'request.created', name: 'Request made', description: 'Someone asked for a title.', group: 'Requests' },
    { id: 'server.update_available', name: 'Update available', description: 'A new Vora version is out.', group: 'Server' }
];

const minutesAgo = (minutes: number) => new Date(Date.now() - minutes * 60_000).toISOString();

const makeDelivery = (overrides: Partial<OutgoingWebhookDelivery>): OutgoingWebhookDelivery => ({
    id: 'd1', at: minutesAgo(5), webhookId: 'w1', webhookName: 'Discord #media', event: 'playback.started',
    ok: true, statusCode: 204, message: 'Delivered', attempts: 1, durationMs: 120,
    ...overrides
});

const makeWebhook = (overrides: Partial<OutgoingWebhook>): OutgoingWebhook => ({
    id: 'w1', name: 'Discord #media', url: 'https://discord.com/api/webhooks/1/abc', format: 'Discord',
    events: ['playback.started', 'library.item_added'], isEnabled: true, createdAt: '2026-12-01T10:00:00Z', lastDelivery: null,
    ...overrides
});

const webhooks = (): OutgoingWebhook[] => [
    makeWebhook({ id: 'w1', lastDelivery: makeDelivery({}) }),
    makeWebhook({
        id: 'w2', name: 'Home Assistant', url: 'http://homeassistant.local:8123/api/webhook/vora', format: 'Json', events: ['request.created'], isEnabled: false,
        lastDelivery: makeDelivery({ id: 'd2', webhookId: 'w2', webhookName: 'Home Assistant', ok: false, statusCode: 500, message: 'Internal Server Error', at: minutesAgo(12) })
    })
];

const deliveries = (): OutgoingWebhookDelivery[] => [
    makeDelivery({ id: 'd1', message: 'Delivered' }),
    makeDelivery({ id: 'd2', webhookId: 'w2', webhookName: 'Home Assistant', event: 'request.created', ok: false, statusCode: null, message: 'Connection refused', attempts: 3, durationMs: 3000 })
];

const renderTab = (path = '/admin/external-connections/outgoing-webhooks') => {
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

const webhookRow = async (name: string) => within(await within(await screen.findByRole('list', { name: 'Outgoing webhooks' })).findByRole('listitem', { name }));

const openAdd = async () => {
    await screen.findByRole('list', { name: 'Outgoing webhooks' });
    await waitFor(() => expect(screen.getByRole('button', { name: 'Add webhook' })).toBeEnabled());
    fireEvent.click(screen.getByRole('button', { name: 'Add webhook' }));
    return within(await screen.findByRole('dialog'));
};

describe('ExternalConnectionsPage, Outgoing Webhooks tab', () => {
    beforeEach(() => {
        vi.resetAllMocks();
        mocks.getWebhooks.mockResolvedValue(webhooks());
        mocks.getWebhookEvents.mockResolvedValue(events);
        mocks.getDeliveries.mockResolvedValue(deliveries());
        mocks.copyText.mockResolvedValue(true);
        mocks.alert.mockResolvedValue(undefined);
        mocks.confirm.mockResolvedValue(true);
    });

    afterEach(cleanup);

    it('lists each webhook with its host, format, events, switch and last delivery', async () => {
        renderTab();

        const discord = await webhookRow('Discord #media');
        expect(discord.getByText('discord.com')).toBeInTheDocument();
        expect(discord.getByText('Discord')).toBeInTheDocument();
        expect(discord.getByText('2 events')).toBeInTheDocument();
        expect(discord.getByText('Last: 5 min ago, ok')).toBeInTheDocument();
        expect(discord.getByRole('switch', { name: 'Send events to Discord #media' })).toHaveAttribute('aria-checked', 'true');

        const home = await webhookRow('Home Assistant');
        expect(home.getByText('homeassistant.local:8123')).toBeInTheDocument();
        expect(home.getByText('JSON')).toBeInTheDocument();
        expect(home.getByText('1 event')).toBeInTheDocument();
        expect(home.getByText('Last: 12 min ago, failed')).toHaveClass('text-[var(--vora-danger-text)]');
        expect(home.getByRole('switch', { name: 'Send events to Home Assistant' })).toHaveAttribute('aria-checked', 'false');
        expect(screen.getByText(/X-Vora-Signature/)).toBeInTheDocument();
    });

    it('lists recent deliveries with their status code and message, and filters by webhook', async () => {
        renderTab('/admin/server/s1/external-connections/outgoing-webhooks');

        const table = within(await screen.findByRole('table'));
        expect(mocks.getDeliveries).toHaveBeenCalledWith(undefined, 50, 's1');
        expect(await table.findByText('HTTP 204 in 120 ms')).toBeInTheDocument();
        expect(table.getByText('Delivered')).toBeInTheDocument();
        expect(table.getByText('No answer in 3000 ms, 3 attempts')).toBeInTheDocument();
        expect(table.getByText('Connection refused')).toBeInTheDocument();
        expect(table.getByText('Request made')).toBeInTheDocument();
        expect(table.getByText('OK')).toBeInTheDocument();
        expect(table.getByText('Failed')).toBeInTheDocument();

        fireEvent.change(screen.getByLabelText('Filter by webhook'), { target: { value: 'w2' } });
        await waitFor(() => expect(mocks.getDeliveries).toHaveBeenCalledWith('w2', 50, 's1'));
    });

    it('creates a webhook with the events picked, a whole group at a time, and shows its secret once', async () => {
        const createdHook = makeWebhook({ id: 'w3', name: 'n8n', url: 'https://n8n.example.com/hook', format: 'Json' });
        mocks.createWebhook.mockResolvedValue({ webhook: createdHook, secret: SECRET });
        renderTab();

        const modal = await openAdd();
        const save = modal.getByRole('button', { name: 'Save' });
        fireEvent.change(modal.getByLabelText(/^Name/), { target: { value: ' n8n ' } });
        fireEvent.change(modal.getByLabelText(/^Address/), { target: { value: 'not an address' } });
        expect(modal.getByText('Enter a full http:// or https:// address.')).toBeInTheDocument();
        fireEvent.change(modal.getByLabelText(/^Address/), { target: { value: 'https://n8n.example.com/hook' } });
        expect(save).toBeDisabled();

        fireEvent.click(modal.getByLabelText('Scan finished'));
        fireEvent.click(modal.getByRole('button', { name: 'Select all Playback' }));
        for (const name of ['Playback started', 'Playback paused', 'Playback resumed', 'Playback stopped']) {
            expect(modal.getByLabelText(name)).toBeChecked();
        }
        expect(modal.getByRole('button', { name: 'Clear Playback' })).toBeInTheDocument();
        expect(modal.getByLabelText('Title added')).not.toBeChecked();
        expect(save).toBeEnabled();
        fireEvent.click(save);

        await waitFor(() => expect(mocks.createWebhook).toHaveBeenCalledWith({
            name: 'n8n',
            url: 'https://n8n.example.com/hook',
            format: 'Json',
            events: ['playback.started', 'playback.paused', 'playback.resumed', 'playback.stopped', 'library.scan_finished'],
            isEnabled: true
        }, undefined));

        const shown = within(await screen.findByRole('dialog'));
        expect(shown.getByRole('heading', { name: 'Webhook added' })).toBeInTheDocument();
        expect(shown.getByDisplayValue(SECRET)).toBeInTheDocument();
        expect(shown.getByText(/You won't see this signing secret again/)).toBeInTheDocument();
        fireEvent.click(shown.getByRole('button', { name: 'Copy signing secret' }));
        await waitFor(() => expect(mocks.copyText).toHaveBeenCalledWith(SECRET));
        expect(mocks.getWebhooks).toHaveBeenCalledTimes(2);
    });

    it('adds a Discord webhook without showing a signing secret', async () => {
        mocks.createWebhook.mockResolvedValue({ webhook: makeWebhook({ id: 'w3', name: 'Discord #new' }), secret: SECRET });
        renderTab();

        const modal = await openAdd();
        fireEvent.change(modal.getByLabelText(/^Name/), { target: { value: 'Discord #new' } });
        fireEvent.change(modal.getByLabelText(/^Address/), { target: { value: 'https://discord.com/api/webhooks/2/def' } });
        fireEvent.change(modal.getByLabelText('Format'), { target: { value: 'Discord' } });
        fireEvent.click(modal.getByLabelText('Scan finished'));
        fireEvent.click(modal.getByRole('button', { name: 'Save' }));

        await waitFor(() => expect(mocks.createWebhook).toHaveBeenCalled());
        await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
        expect(screen.queryByDisplayValue(SECRET)).not.toBeInTheDocument();
        expect(screen.queryByText(/You won't see this signing secret again/)).not.toBeInTheDocument();
        await waitFor(() => expect(mocks.getWebhooks).toHaveBeenCalledTimes(2));
    });

    it('clears a whole group of events again', async () => {
        renderTab();

        const modal = await openAdd();
        fireEvent.click(modal.getByRole('button', { name: 'Select all Library' }));
        expect(modal.getByLabelText('Title added')).toBeChecked();
        fireEvent.click(modal.getByRole('button', { name: 'Clear Library' }));
        expect(modal.getByLabelText('Title added')).not.toBeChecked();
        expect(modal.getByLabelText('Scan finished')).not.toBeChecked();
    });

    it('sends a test and shows what came back', async () => {
        mocks.testWebhook
            .mockResolvedValueOnce(makeDelivery({ id: 't1', event: 'test', ok: true, statusCode: 200, message: 'Accepted', durationMs: 87 }))
            .mockResolvedValueOnce(makeDelivery({ id: 't2', event: 'test', ok: false, statusCode: 404, message: 'Unknown Webhook', durationMs: 40 }));
        renderTab('/admin/server/s1/external-connections/outgoing-webhooks');

        const discord = await webhookRow('Discord #media');
        fireEvent.click(discord.getByRole('button', { name: 'Send test to Discord #media' }));

        const passed = await discord.findByText('HTTP 200 in 87 ms');
        expect(mocks.testWebhook).toHaveBeenCalledWith('w1', 's1');
        expect(within(passed.parentElement as HTMLElement).getByText('OK')).toBeInTheDocument();
        await waitFor(() => expect(mocks.getWebhooks).toHaveBeenCalledTimes(2));
        await waitFor(() => expect(mocks.getDeliveries).toHaveBeenCalledTimes(2));

        fireEvent.click(discord.getByRole('button', { name: 'Send test to Discord #media' }));
        const failed = await discord.findByText('HTTP 404 in 40 ms');
        const result = within(failed.parentElement as HTMLElement);
        expect(result.getByText('Failed')).toBeInTheDocument();
        expect(result.getByText('Unknown Webhook')).toBeInTheDocument();
    });

    it('says so when the test could not be sent at all', async () => {
        mocks.testWebhook.mockRejectedValue(Object.assign(new Error('Not found'), { isAxiosError: true, response: { status: 404, data: { error: 'That webhook no longer exists.' } } }));
        renderTab();

        const home = await webhookRow('Home Assistant');
        fireEvent.click(home.getByRole('button', { name: 'Send test to Home Assistant' }));

        expect(await home.findByRole('alert')).toHaveTextContent('That webhook no longer exists.');
    });

    it('turns a webhook on from its switch, keeping everything else', async () => {
        mocks.updateWebhook.mockResolvedValue(makeWebhook({ id: 'w2', isEnabled: true }));
        renderTab();

        const home = await webhookRow('Home Assistant');
        fireEvent.click(home.getByRole('switch', { name: 'Send events to Home Assistant' }));

        await waitFor(() => expect(mocks.updateWebhook).toHaveBeenCalledWith('w2', {
            name: 'Home Assistant',
            url: 'http://homeassistant.local:8123/api/webhook/vora',
            format: 'Json',
            events: ['request.created'],
            isEnabled: true
        }, undefined));
        await waitFor(() => expect(mocks.getWebhooks).toHaveBeenCalledTimes(2));
    });

    it('edits a webhook, and makes a new secret only after a confirm, for JSON webhooks only', async () => {
        mocks.regenerateWebhookSecret.mockResolvedValue({ secret: 'fresh-secret' });
        mocks.updateWebhook.mockResolvedValue(makeWebhook({}));
        renderTab();

        fireEvent.click((await webhookRow('Discord #media')).getByRole('button', { name: 'Edit Discord #media' }));
        const modal = within(await screen.findByRole('dialog'));
        expect(modal.getByLabelText('Format')).toHaveValue('Discord');
        expect(modal.getByLabelText('Playback started')).toBeChecked();
        expect(modal.getByLabelText('Title added')).toBeChecked();
        expect(modal.queryByText('Signing secret')).not.toBeInTheDocument();
        expect(modal.queryByRole('button', { name: 'New secret' })).not.toBeInTheDocument();

        fireEvent.change(modal.getByLabelText('Format'), { target: { value: 'Json' } });
        fireEvent.click(modal.getByRole('button', { name: 'New secret' }));
        await waitFor(() => expect(mocks.regenerateWebhookSecret).toHaveBeenCalledWith('w1', undefined));
        expect(mocks.confirm.mock.calls[0][0]).toMatchObject({ tone: 'danger' });
        const dialogs = await screen.findAllByRole('dialog');
        expect(dialogs).toHaveLength(2);
        const shown = within(dialogs[1]);
        expect(shown.getByRole('heading', { name: 'New signing secret' })).toBeInTheDocument();
        expect(shown.getByDisplayValue('fresh-secret')).toBeInTheDocument();
        fireEvent.click(shown.getByRole('button', { name: 'Done' }));
        await waitFor(() => expect(screen.getAllByRole('dialog')).toHaveLength(1));

        fireEvent.click(modal.getByRole('button', { name: 'Save' }));
        await waitFor(() => expect(mocks.updateWebhook).toHaveBeenCalledWith('w1', {
            name: 'Discord #media',
            url: 'https://discord.com/api/webhooks/1/abc',
            format: 'Json',
            events: ['playback.started', 'library.item_added'],
            isEnabled: true
        }, undefined));
    });

    it('deletes a webhook only after the admin confirms', async () => {
        mocks.confirm.mockResolvedValueOnce(false).mockResolvedValueOnce(true);
        mocks.deleteWebhook.mockResolvedValue(undefined);
        renderTab();

        fireEvent.click((await webhookRow('Home Assistant')).getByRole('button', { name: 'Edit Home Assistant' }));
        const modal = within(await screen.findByRole('dialog'));
        fireEvent.click(modal.getByRole('button', { name: 'Delete webhook' }));
        await waitFor(() => expect(mocks.confirm).toHaveBeenCalledTimes(1));
        expect(mocks.confirm.mock.calls[0][0]).toMatchObject({ title: 'Delete this webhook?', tone: 'danger' });
        expect(mocks.deleteWebhook).not.toHaveBeenCalled();

        fireEvent.click(modal.getByRole('button', { name: 'Delete webhook' }));
        await waitFor(() => expect(mocks.deleteWebhook).toHaveBeenCalledWith('w2', undefined));
        await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
    });

    it('fills its controls on keyboard focus instead of drawing a ring', async () => {
        renderTab();

        const discord = await webhookRow('Discord #media');
        for (const control of [
            discord.getByRole('switch', { name: 'Send events to Discord #media' }),
            discord.getByRole('button', { name: 'Send test to Discord #media' }),
            discord.getByRole('button', { name: 'Edit Discord #media' })
        ]) {
            expect(control.className).toContain('focus-visible:bg-[var(--vora-accent-500)]!');
            expect(control.className).toContain('focus-visible:outline-none!');
        }
        const modal = await openAdd();
        const row = modal.getByLabelText('Playback started').closest('label') as HTMLElement;
        expect(row.className).toContain('has-[:focus-visible]:bg-[var(--vora-accent-500)]');
    });
});
