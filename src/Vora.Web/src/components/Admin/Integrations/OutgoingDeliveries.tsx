import type { OutgoingWebhook, OutgoingWebhookDelivery } from '../../../api/Integrations/integrationsService';
import { formatDateTime } from '../../../utils/serverTime';
import { FOCUS_FILL } from '../ExternalConnections/libraryUpdates';
import { deliveryOutcome } from './integrations';

interface OutgoingDeliveriesProps {
    deliveries: OutgoingWebhookDelivery[] | null;
    webhooks: OutgoingWebhook[];
    eventName: (id: string) => string;
    filter: string;
    refreshing: boolean;
    onFilterChange: (webhookId: string) => void;
    onRefresh: () => void;
}

const TH = 'py-3 text-left';
const TD = 'py-3 align-top';
const FIRST = 'pl-6 pr-3 max-md:pl-4';
const MID = 'pr-3';
const LAST = 'pr-6 max-md:pr-4';

export function SentMarker({ ok }: { ok: boolean }) {
    return (
        <span className={`inline-flex items-center gap-1 font-semibold ${ok ? 'text-[var(--vora-success-text)]' : 'text-[var(--vora-danger-text)]'}`}>
            <svg aria-hidden="true" viewBox="0 0 24 24" className="h-4 w-4 shrink-0" fill="none" stroke="currentColor" strokeWidth={2.5} strokeLinecap="round" strokeLinejoin="round">
                {ok ? <path d="M5 13l4 4L19 7" /> : <path d="M6 18L18 6M6 6l12 12" />}
            </svg>
            {ok ? 'OK' : 'Failed'}
        </span>
    );
}

export default function OutgoingDeliveries({ deliveries, webhooks, eventName, filter, refreshing, onFilterChange, onRefresh }: OutgoingDeliveriesProps) {
    return (
        <section className="vora-card overflow-hidden p-0" aria-labelledby="outgoing-deliveries-title">
            <header className="flex flex-wrap items-center justify-between gap-3 border-b border-[var(--vora-border-subtle)] px-6 py-4 max-md:px-4">
                <div className="min-w-0">
                    <h2 id="outgoing-deliveries-title" className="text-base font-semibold text-[var(--vora-text-primary)]">Recent deliveries</h2>
                    <p className="mt-0.5 text-xs text-[var(--vora-text-muted)]">What Vora last sent, newest first. The server keeps the last 200 and forgets them when it restarts.</p>
                </div>
                <div className="flex items-center gap-2 max-md:w-full max-md:flex-wrap">
                    <select
                        aria-label="Filter by webhook"
                        value={filter}
                        onChange={e => onFilterChange(e.target.value)}
                        className="vora-input w-auto min-w-0 cursor-pointer text-xs max-md:flex-1"
                    >
                        <option value="">All webhooks</option>
                        {webhooks.map(webhook => <option key={webhook.id} value={webhook.id}>{webhook.name}</option>)}
                    </select>
                    <button type="button" onClick={onRefresh} disabled={refreshing} className={`vora-button-secondary cursor-pointer text-xs disabled:opacity-50 ${FOCUS_FILL}`}>
                        {refreshing ? 'Refreshing…' : 'Refresh'}
                    </button>
                </div>
            </header>

            {deliveries === null ? (
                <div className="p-6"><div className="vora-skeleton h-24" /></div>
            ) : deliveries.length === 0 ? (
                <div className="p-8 text-center text-sm text-[var(--vora-text-muted)]">
                    Nothing sent yet. Press Send test on a webhook to try it.
                </div>
            ) : (
                <div className="overflow-x-auto">
                    <table className="w-full text-sm max-md:min-w-[44rem]">
                        <thead>
                            <tr className="border-b border-[var(--vora-border-subtle)] text-[10px] font-bold uppercase tracking-wider text-[var(--vora-text-muted)]">
                                <th scope="col" className={`${TH} ${FIRST}`}>Time</th>
                                <th scope="col" className={`${TH} ${MID}`}>Webhook</th>
                                <th scope="col" className={`${TH} ${MID}`}>Event</th>
                                <th scope="col" className={`${TH} ${MID}`}>Outcome</th>
                                <th scope="col" className={`${TH} ${LAST}`}>Message</th>
                            </tr>
                        </thead>
                        <tbody>
                            {deliveries.map(delivery => (
                                <tr key={delivery.id} className="border-b border-[var(--vora-border-subtle)] last:border-b-0">
                                    <td className={`${TD} ${FIRST} whitespace-nowrap text-[var(--vora-text-secondary)]`}>{formatDateTime(delivery.at)}</td>
                                    <td className={`${TD} ${MID} whitespace-nowrap text-[var(--vora-text-primary)]`}>{delivery.webhookName}</td>
                                    <td className={`${TD} ${MID} whitespace-nowrap text-[var(--vora-text-secondary)]`}>{eventName(delivery.event)}</td>
                                    <td className={`${TD} ${MID} whitespace-nowrap`}>
                                        <div className="flex flex-col gap-0.5">
                                            <SentMarker ok={delivery.ok} />
                                            <span className="text-xs text-[var(--vora-text-muted)]">{deliveryOutcome(delivery)}</span>
                                        </div>
                                    </td>
                                    <td className={`${TD} ${LAST} text-xs text-[var(--vora-text-secondary)]`}>
                                        <div className="max-w-[24rem] break-words">{delivery.message}</div>
                                    </td>
                                </tr>
                            ))}
                        </tbody>
                    </table>
                </div>
            )}
        </section>
    );
}
