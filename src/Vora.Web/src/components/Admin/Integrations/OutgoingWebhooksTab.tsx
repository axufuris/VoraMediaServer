import { useCallback, useEffect, useState } from 'react';
import {
    integrationsService,
    type CreatedOutgoingWebhook,
    type OutgoingWebhook,
    type OutgoingWebhookDelivery,
    type OutgoingWebhookEvent
} from '../../../api/Integrations/integrationsService';
import { useDialog } from '../../../dialogs';
import { webhookErrorMessage } from '../ExternalConnections/connectionForm';
import OutgoingDeliveries, { SentMarker } from './OutgoingDeliveries';
import OutgoingWebhookModal from './OutgoingWebhookModal';
import Pill from './Pill';
import SecretOnceModal from './SecretOnceModal';
import { deliveryOutcome, lastSentText, urlHost } from './integrations';
import Button from '../../Client/Primitives/Button';
import Switch from '../../Client/Primitives/Switch';

const DELIVERY_LIMIT = 50;
const MINUTE = 60_000;

type ModalState = { kind: 'add' } | { kind: 'edit'; id: string } | null;
type TestState = { kind: 'sending' } | { kind: 'done'; delivery: OutgoingWebhookDelivery } | { kind: 'error'; message: string };
type ShownSecret = { name: string; secret: string; isNew: boolean };

interface OutgoingWebhooksTabProps {
    serverId?: string;
}

function EnabledSwitch({ webhook, busy, onToggle }: { webhook: OutgoingWebhook; busy: boolean; onToggle: () => void }) {
    return (
        <span className="inline-flex items-center gap-2 text-xs font-semibold text-[var(--vora-text-secondary)]">
            <Switch checked={webhook.isEnabled} onChange={onToggle} disabled={busy} aria-label={`Send events to ${webhook.name}`} />
            {webhook.isEnabled ? 'On' : 'Off'}
        </span>
    );
}

function TestResult({ state }: { state: TestState }) {
    if (state.kind === 'sending') {
        return <p role="status" className="text-xs text-[var(--vora-text-muted)]">Sending a test event…</p>;
    }
    if (state.kind === 'error') {
        return <p role="alert" className="text-xs font-semibold text-[var(--vora-danger-text)]">{state.message}</p>;
    }
    const { delivery } = state;
    return (
        <div role="status" className={`flex flex-wrap items-center gap-x-3 gap-y-1 rounded-md p-2 text-xs ${delivery.ok ? 'bg-[var(--vora-success-soft)]' : 'bg-[var(--vora-danger-soft)]'}`}>
            <span className="font-semibold text-[var(--vora-text-primary)]">Test:</span>
            <SentMarker ok={delivery.ok} />
            <span className="text-[var(--vora-text-secondary)]">{deliveryOutcome(delivery)}</span>
            {delivery.message && <span className="min-w-0 break-words text-[var(--vora-text-secondary)]">{delivery.message}</span>}
        </div>
    );
}

export default function OutgoingWebhooksTab({ serverId }: OutgoingWebhooksTabProps) {
    const dialog = useDialog();
    const [webhooks, setWebhooks] = useState<OutgoingWebhook[] | null>(null);
    const [events, setEvents] = useState<OutgoingWebhookEvent[] | null>(null);
    const [pickedFilter, setPickedFilter] = useState('');
    const [fetched, setFetched] = useState<{ key: string; list: OutgoingWebhookDelivery[] } | null>(null);
    const [refreshing, setRefreshing] = useState(false);
    const [modal, setModal] = useState<ModalState>(null);
    const [shownSecret, setShownSecret] = useState<ShownSecret | null>(null);
    const [tests, setTests] = useState<Record<string, TestState>>({});
    const [toggling, setToggling] = useState<string | null>(null);
    const [now, setNow] = useState(() => Date.now());

    const filter = webhooks?.some(webhook => webhook.id === pickedFilter) ? pickedFilter : '';
    const deliveriesKey = `${serverId ?? ''}|${filter}`;
    const deliveries = fetched?.key === deliveriesKey ? fetched.list : null;

    const reloadWebhooks = useCallback(() => integrationsService.getWebhooks(serverId)
        .then(list => {
            setWebhooks(list);
            setNow(Date.now());
        })
        .catch(() => dialog.alert('Failed to load the outgoing webhooks.')), [serverId, dialog]);

    const reloadDeliveries = useCallback(() => integrationsService.getDeliveries(filter || undefined, DELIVERY_LIMIT, serverId)
        .then(list => setFetched({ key: deliveriesKey, list })), [filter, deliveriesKey, serverId]);

    useEffect(() => {
        let cancelled = false;
        integrationsService.getWebhookEvents(serverId)
            .then(list => { if (!cancelled) setEvents(list); })
            .catch(() => {
                if (cancelled) return;
                setEvents([]);
                dialog.alert('Failed to load the events Vora can send.');
            });
        integrationsService.getWebhooks(serverId)
            .then(list => {
                if (cancelled) return;
                setWebhooks(list);
                setNow(Date.now());
            })
            .catch(() => {
                if (cancelled) return;
                setWebhooks([]);
                dialog.alert('Failed to load the outgoing webhooks.');
            });
        return () => { cancelled = true; };
    }, [serverId, dialog]);

    useEffect(() => {
        let cancelled = false;
        integrationsService.getDeliveries(filter || undefined, DELIVERY_LIMIT, serverId)
            .then(list => {
                if (cancelled) return;
                setFetched({ key: deliveriesKey, list });
                setNow(Date.now());
            })
            .catch(() => {
                if (cancelled) return;
                setFetched({ key: deliveriesKey, list: [] });
                dialog.alert('Failed to load recent deliveries.');
            });
        return () => { cancelled = true; };
    }, [serverId, filter, deliveriesKey, dialog]);

    useEffect(() => {
        const timer = window.setInterval(() => setNow(Date.now()), MINUTE);
        return () => window.clearInterval(timer);
    }, []);

    const eventName = (id: string) => events?.find(event => event.id === id)?.name ?? id;

    const refresh = async () => {
        setRefreshing(true);
        try {
            await Promise.all([reloadDeliveries(), reloadWebhooks()]);
        } catch {
            await dialog.alert('Failed to refresh recent deliveries.');
        } finally {
            setRefreshing(false);
        }
    };

    const sendTest = async (webhook: OutgoingWebhook) => {
        setTests(current => ({ ...current, [webhook.id]: { kind: 'sending' } }));
        try {
            const delivery = await integrationsService.testWebhook(webhook.id, serverId);
            setTests(current => ({ ...current, [webhook.id]: { kind: 'done', delivery } }));
            reloadWebhooks();
            reloadDeliveries().catch(console.error);
        } catch (err) {
            setTests(current => ({ ...current, [webhook.id]: { kind: 'error', message: webhookErrorMessage(err, 'The test could not be sent.') } }));
        }
    };

    const toggle = async (webhook: OutgoingWebhook) => {
        setToggling(webhook.id);
        try {
            await integrationsService.updateWebhook(webhook.id, {
                name: webhook.name,
                url: webhook.url,
                format: webhook.format,
                events: webhook.events,
                isEnabled: !webhook.isEnabled
            }, serverId);
            await reloadWebhooks();
        } catch (err) {
            await dialog.alert(webhookErrorMessage(err, 'The webhook could not be changed.'));
        } finally {
            setToggling(null);
        }
    };

    const add = () => {
        if (!events || events.length === 0) {
            dialog.alert('This server has no events to send.');
            return;
        }
        setModal({ kind: 'add' });
    };

    const closeModal = () => setModal(null);
    const editing = modal?.kind === 'edit' ? webhooks?.find(webhook => webhook.id === modal.id) ?? null : null;

    const created = (result: CreatedOutgoingWebhook) => {
        closeModal();
        if (result.webhook.format === 'Json') setShownSecret({ name: result.webhook.name, secret: result.secret, isNew: true });
        reloadWebhooks();
    };

    const saved = () => {
        closeModal();
        reloadWebhooks();
    };

    return (
        <>
            <div className="space-y-6">
                <p className="max-w-2xl text-sm text-[var(--vora-text-secondary)]">
                    These are outgoing webhooks: Vora tells another app when something happens, such as playback starting, a title arriving or a request being approved. Send events to Discord, Home Assistant, n8n or anything that takes a webhook.
                </p>

                <section aria-labelledby="outgoing-webhooks-title" className="vora-card overflow-hidden p-0">
                    <header className="flex flex-wrap items-center justify-between gap-3 border-b border-[var(--vora-border-subtle)] px-6 py-4 max-md:px-4">
                        <div className="min-w-0">
                            <h2 id="outgoing-webhooks-title" className="text-base font-semibold text-[var(--vora-text-primary)]">Outgoing webhooks</h2>
                            <p className="mt-0.5 max-w-2xl text-xs text-[var(--vora-text-muted)]">
                                JSON webhooks are signed. Each POST carries X-Vora-Event, X-Vora-Delivery, X-Vora-Timestamp (unix seconds) and X-Vora-Signature: sha256= and the hex HMAC-SHA256 of "timestamp.body" with the webhook's secret.
                            </p>
                        </div>
                        <Button type="button" onClick={add} disabled={events === null} variant="primary">
                            Add webhook
                        </Button>
                    </header>

                    {webhooks === null ? (
                        <div className="p-6"><div className="vora-skeleton h-20" /></div>
                    ) : webhooks.length === 0 ? (
                        <div className="p-8 text-center text-sm text-[var(--vora-text-muted)]">No outgoing webhooks yet.</div>
                    ) : (
                        <ul aria-label="Outgoing webhooks" className="divide-y divide-[var(--vora-border-subtle)]">
                            {webhooks.map(webhook => {
                                const failed = webhook.lastDelivery !== null && !webhook.lastDelivery.ok;
                                const test = tests[webhook.id];
                                return (
                                    <li key={webhook.id} aria-label={webhook.name} className="space-y-2 px-6 py-4 max-md:px-4">
                                        <div className="flex items-center justify-between gap-3 max-md:flex-wrap">
                                            <div className="min-w-0 max-md:basis-full">
                                                <div className="flex flex-wrap items-center gap-2">
                                                    <span className="truncate text-sm font-semibold text-[var(--vora-text-primary)]">{webhook.name}</span>
                                                    <Pill tone={webhook.format === 'Discord' ? 'accent' : 'neutral'}>{webhook.format === 'Discord' ? 'Discord' : 'JSON'}</Pill>
                                                    <span className="text-xs text-[var(--vora-text-muted)]">{webhook.events.length === 1 ? '1 event' : `${webhook.events.length} events`}</span>
                                                </div>
                                                <div className="mt-0.5 flex flex-wrap items-center gap-x-3 text-xs">
                                                    <span className="truncate font-mono text-[var(--vora-text-secondary)]" title={webhook.url}>{urlHost(webhook.url)}</span>
                                                    <span className={failed ? 'font-semibold text-[var(--vora-danger-text)]' : 'text-[var(--vora-text-muted)]'}>
                                                        {lastSentText(webhook.lastDelivery, now)}
                                                    </span>
                                                </div>
                                            </div>
                                            <div className="flex shrink-0 flex-wrap items-center gap-2">
                                                <EnabledSwitch webhook={webhook} busy={toggling === webhook.id} onToggle={() => toggle(webhook)} />
                                                <Button type="button" onClick={() => sendTest(webhook)} disabled={test?.kind === 'sending'} aria-label={`Send test to ${webhook.name}`} size="xs">
                                                    Send test
                                                </Button>
                                                <Button type="button" onClick={() => setModal({ kind: 'edit', id: webhook.id })} aria-label={`Edit ${webhook.name}`} size="xs">
                                                    Edit
                                                </Button>
                                            </div>
                                        </div>
                                        {test && <TestResult state={test} />}
                                    </li>
                                );
                            })}
                        </ul>
                    )}
                </section>

                <OutgoingDeliveries
                    deliveries={deliveries}
                    webhooks={webhooks ?? []}
                    eventName={eventName}
                    filter={filter}
                    refreshing={refreshing}
                    onFilterChange={setPickedFilter}
                    onRefresh={refresh}
                />
            </div>

            {modal?.kind === 'add' && events && (
                <OutgoingWebhookModal
                    key="add"
                    webhook={null}
                    events={events}
                    serverId={serverId}
                    covered={shownSecret !== null}
                    onCreated={created}
                    onSaved={saved}
                    onSecret={() => undefined}
                    onClose={closeModal}
                />
            )}
            {editing && events && (
                <OutgoingWebhookModal
                    key={editing.id}
                    webhook={editing}
                    events={events}
                    serverId={serverId}
                    covered={shownSecret !== null}
                    onCreated={closeModal}
                    onSaved={saved}
                    onSecret={secret => setShownSecret({ name: editing.name, secret, isNew: false })}
                    onClose={closeModal}
                />
            )}
            {shownSecret && (
                <SecretOnceModal
                    title={shownSecret.isNew ? 'Webhook added' : 'New signing secret'}
                    subtitle={shownSecret.name}
                    label="Signing secret"
                    noun="signing secret"
                    secret={shownSecret.secret}
                    onClose={() => setShownSecret(null)}
                >
                    <p className="text-sm text-[var(--vora-text-secondary)]">
                        Use it to check the X-Vora-Signature header on each delivery: the hex HMAC-SHA256 of the X-Vora-Timestamp value, a dot and the body. A Discord webhook does not need it.
                    </p>
                </SecretOnceModal>
            )}
        </>
    );
}
