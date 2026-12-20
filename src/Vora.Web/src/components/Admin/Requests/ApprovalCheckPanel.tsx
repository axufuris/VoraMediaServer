import { useState } from 'react';
import { discoveryService, type DiscoveryItem } from '../../../api/Discovery/discoveryService';
import { requestApprovalService, type ApprovalCheck, type ApprovalCheckOutcome, type RequestDecision } from '../../../api/Discovery/requestApprovalService';
import HealthBadge from '../Primitives/HealthBadge';
import { reasonLabel, sizeSummary } from './approvalText';

const OUTCOME: Record<ApprovalCheckOutcome, { label: string; tone: 'ok' | 'error' | 'neutral' }> = {
    Passed: { label: 'Pass', tone: 'ok' },
    Failed: { label: 'Fail', tone: 'error' },
    Off: { label: 'Off', tone: 'neutral' },
};

function CheckTable({ checks }: { checks: ApprovalCheck[] }) {
    return (
        <div className="mt-4 overflow-x-auto rounded-[var(--vora-radius-md)] border border-[var(--vora-border-subtle)]">
            <table className="w-full text-left text-xs">
                <thead className="bg-[var(--vora-bg-surface)] text-[var(--vora-text-muted)]">
                    <tr>
                        <th scope="col" className="px-3 py-2 font-semibold">Rule</th>
                        <th scope="col" className="px-3 py-2 font-semibold">This title</th>
                        <th scope="col" className="px-3 py-2 font-semibold max-md:hidden">Rule allows</th>
                        <th scope="col" className="px-3 py-2 font-semibold text-right">Result</th>
                    </tr>
                </thead>
                <tbody>
                    {checks.map(check => {
                        const failed = check.outcome === 'Failed';
                        return (
                            <tr
                                key={check.rule}
                                className={`border-t border-[var(--vora-border-subtle)] ${failed ? 'bg-[var(--vora-danger-soft)]' : ''}`}
                            >
                                <td className={`px-3 py-2 font-semibold ${failed ? 'text-[var(--vora-danger-text)]' : 'text-[var(--vora-text-primary)]'}`}>{check.rule}</td>
                                <td className="px-3 py-2 text-[var(--vora-text-primary)]">
                                    {check.found}
                                    <span className="mt-0.5 block text-[var(--vora-text-muted)] md:hidden">{check.allowed}</span>
                                </td>
                                <td className="px-3 py-2 text-[var(--vora-text-secondary)] max-md:hidden">{check.allowed}</td>
                                <td className="px-3 py-2 text-right">
                                    <HealthBadge tone={OUTCOME[check.outcome].tone} showDot={false}>{OUTCOME[check.outcome].label}</HealthBadge>
                                </td>
                            </tr>
                        );
                    })}
                </tbody>
            </table>
        </div>
    );
}

interface ApprovalCheckPanelProps {
    serverId?: string;
    hasUnsavedChanges: boolean;
}

// Looks a title up on TMDB and says what the saved rules would do with a request for it.
export default function ApprovalCheckPanel({ serverId, hasUnsavedChanges }: ApprovalCheckPanelProps) {
    const [query, setQuery] = useState('');
    const [results, setResults] = useState<DiscoveryItem[]>([]);
    const [picked, setPicked] = useState<DiscoveryItem | null>(null);
    const [decision, setDecision] = useState<RequestDecision | null>(null);
    const [error, setError] = useState<string | null>(null);
    const [busy, setBusy] = useState(false);

    const search = async (e: React.SyntheticEvent) => {
        e.preventDefault();
        if (!query.trim()) return;
        setBusy(true);
        setError(null);
        try {
            setResults((await discoveryService.search(query.trim(), serverId)).filter(r => r.type === 'TvShow' || r.type === 'Movie').slice(0, 6));
        } catch {
            setError('Search needs TMDB to be set up under Plugins.');
        } finally {
            setBusy(false);
        }
    };

    const check = async (item: DiscoveryItem) => {
        setPicked(item);
        setDecision(null);
        setError(null);
        setBusy(true);
        try {
            setDecision(await requestApprovalService.check({
                externalId: item.externalId,
                providerId: item.providerId,
                type: item.type === 'Movie' ? 'Movie' : 'TvShow',
            }, serverId));
        } catch {
            setError(`Couldn't check "${item.title}".`);
        } finally {
            setBusy(false);
        }
    };

    const size = decision ? sizeSummary(decision.missingEpisodes, decision.missingSeasons) : null;

    return (
        <section className="vora-card p-6 max-md:p-4">
            <h3 className="text-base font-semibold text-[var(--vora-text-primary)]">Try a title</h3>
            <p className="mt-1 text-sm text-[var(--vora-text-secondary)]">
                See what would happen if someone requested it now.{hasUnsavedChanges && ' Uses the saved settings, so save first to try your changes.'}
            </p>

            <form onSubmit={search} className="mt-4 flex gap-2">
                <input
                    type="search"
                    value={query}
                    onChange={e => setQuery(e.target.value)}
                    placeholder="Search for a show or movie"
                    className="vora-input flex-1"
                    aria-label="Title to try"
                />
                <button type="submit" disabled={busy || !query.trim()} className="vora-button-secondary shrink-0">Search</button>
            </form>

            {results.length > 0 && (
                <ul className="mt-3 flex flex-wrap gap-2">
                    {results.map(item => (
                        <li key={`${item.type}-${item.externalId}`}>
                            <button
                                type="button"
                                onClick={() => check(item)}
                                aria-pressed={picked?.externalId === item.externalId}
                                className={`cursor-pointer rounded-full border px-3 py-1 text-xs transition-colors ${picked?.externalId === item.externalId
                                    ? 'border-[var(--vora-accent-500)] text-[var(--vora-text-primary)]'
                                    : 'border-[var(--vora-border-subtle)] text-[var(--vora-text-secondary)] hover:border-[var(--vora-border-strong)]'}`}
                            >
                                {item.title}{item.year ? ` (${item.year})` : ''} · {item.type === 'Movie' ? 'Movie' : 'Show'}
                            </button>
                        </li>
                    ))}
                </ul>
            )}

            {error && <p role="alert" className="mt-3 text-sm text-[var(--vora-danger-text)]">{error}</p>}

            {picked && decision && (
                <div className="mt-4 rounded-[var(--vora-radius-md)] border border-[var(--vora-border-subtle)] bg-[var(--vora-bg-sunken)] p-4" aria-live="polite">
                    <div className="flex flex-wrap items-center gap-2">
                        <span className="text-sm font-semibold text-[var(--vora-text-primary)]">{picked.title}</span>
                        {decision.requestStatus === 'Denied'
                            ? <HealthBadge tone="neutral">No request</HealthBadge>
                            : decision.autoApproved
                                ? <HealthBadge tone="ok">Approved automatically</HealthBadge>
                                : <HealthBadge tone="warn">Waits for approval</HealthBadge>}
                        {size && <span className="text-xs text-[var(--vora-text-muted)]">{size}</span>}
                    </div>
                    {decision.messages.length > 0 && (
                        <p className="mt-3 text-xs font-bold uppercase tracking-widest text-[var(--vora-text-muted)]">
                            {decision.reasons.length === 1 ? 'What makes it wait' : `What makes it wait (${decision.reasons.length})`}
                        </p>
                    )}
                    {decision.messages.length > 0 && (
                        <ul className="mt-1.5 space-y-1.5">
                            {decision.reasons.map((code, i) => (
                                <li key={code} className="flex items-start gap-2 text-sm text-[var(--vora-text-secondary)]">
                                    <span className="mt-0.5 shrink-0 rounded bg-[var(--vora-bg-raised)] px-1.5 py-0.5 text-[10px] font-bold uppercase tracking-wider text-[var(--vora-text-muted)]">{reasonLabel(code)}</span>
                                    <span>{decision.messages[i]}</span>
                                </li>
                            ))}
                        </ul>
                    )}
                    {decision.checks.length > 0 && <CheckTable checks={decision.checks} />}
                </div>
            )}
        </section>
    );
}
