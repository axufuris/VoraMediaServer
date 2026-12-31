import { useEffect, useState, useMemo, useCallback } from 'react';
import { useParams } from 'react-router-dom';
import { aiStatsService, type AiStatsDashboardVM, AI_FEATURE_OPTIONS, aiFeatureLabel } from '../../api/System/aiStatsService';
import { useDialog } from '../../dialogs';
import PageHeader from '../../components/Admin/Primitives/PageHeader';
import StatCard from '../../components/Admin/Primitives/StatCard';
import HealthBadge from '../../components/Admin/Primitives/HealthBadge';
import EmptyState from '../../components/Admin/Primitives/EmptyState';
import { estimateAiCost } from '../../utils/aiPricing';
import Button from '../../components/Client/Primitives/Button';
import { SelectField, TextField } from '../../components/Client/Primitives/Field';

const getLocalDateString = (date: Date) => {
    const year = date.getFullYear();
    const month = String(date.getMonth() + 1).padStart(2, '0');
    const day = String(date.getDate()).padStart(2, '0');
    return `${year}-${month}-${day}`;
};

export default function AiStatsPage() {
    const dialog = useDialog();
    const { serverId } = useParams<{ serverId?: string }>();
    const [data, setData] = useState<AiStatsDashboardVM | null>(null);
    const [loading, setLoading] = useState(true);
    const [isTriggering, setIsTriggering] = useState(false);

    const today = useMemo(() => new Date(), []);
    const firstOfMonth = useMemo(() => new Date(today.getFullYear(), today.getMonth(), 1), [today]);

    const [startDate, setStartDate] = useState(getLocalDateString(firstOfMonth));
    const [endDate, setEndDate] = useState(getLocalDateString(today));
    const [page, setPage] = useState(1);
    const [pageSize, setPageSize] = useState(10);
    const [feature, setFeature] = useState('');

    const fetchStats = useCallback(async () => {
        setLoading(true);
        try {
            const dashboard = await aiStatsService.getDashboard(startDate || undefined, endDate || undefined, page, pageSize, feature || undefined, serverId);
            setData(dashboard);
        } catch (error) {
            console.error('Failed to fetch AI stats', error);
        } finally {
            setLoading(false);
        }
    }, [startDate, endDate, page, pageSize, feature, serverId]);

    useEffect(() => {
        fetchStats();
    }, [fetchStats]);

    const handleFilter = (e: React.SyntheticEvent) => {
        e.preventDefault();
        setPage(1);
        fetchStats();
    };

    const resetFilters = () => {
        setStartDate(getLocalDateString(firstOfMonth));
        setEndDate(getLocalDateString(today));
        setPage(1);
    };

    const handlePageSizeChange = (e: React.ChangeEvent<HTMLSelectElement>) => {
        setPageSize(Number(e.target.value));
        setPage(1);
    };

    const handleTriggerTask = async () => {
        setIsTriggering(true);
        try {
            await aiStatsService.triggerAiTask(serverId);
            await dialog.alert('The AI Vector Generation task has been added to the background queue.');
        } catch (error) {
            console.error(error);
            await dialog.alert('Failed to trigger the background task.');
        } finally {
            setIsTriggering(false);
        }
    };

    const costTotals = useMemo(() => {
        const stats = data?.dailyStats ?? [];
        const prompt = stats.reduce((sum, stat) => sum + stat.promptTokens, 0);
        const comp = stats.reduce((sum, stat) => sum + stat.completionTokens, 0);
        return { prompt, comp, total: prompt + comp, ...estimateAiCost(stats) };
    }, [data]);

    return (
        <div data-vora-page="">
            <PageHeader
                title="AI Usage"
                description="How much AI everyone has used, with an estimated cost for OpenAI's models. AI services charge by the token, about three quarters of a word."
                actions={
                    <>
                        <Button
                            type="button"
                            onClick={handleTriggerTask}
                            disabled={isTriggering}
                            variant="primary"
                        >
                            <svg className="w-4 h-4" fill="none" stroke="currentColor" viewBox="0 0 24 24"><path strokeLinecap="round" strokeLinejoin="round" strokeWidth={2} d="M13 10V3L4 14h7v7l9-11h-7z" /></svg>
                            {isTriggering ? 'Starting…' : 'Read new titles now'}
                        </Button>
                    </>
                }
            />

            <div className="p-8 max-md:p-4 max-w-7xl mx-auto space-y-6">
                <form onSubmit={handleFilter} className="vora-card p-4 flex flex-wrap items-end gap-3">
                    <div>
                        <label className="block text-[10px] font-bold uppercase tracking-widest text-[var(--vora-text-muted)] mb-1">Start Date</label>
                        <TextField
                            type="date"
                            value={startDate}
                            onChange={e => setStartDate(e.target.value)}
                        />
                    </div>
                    <div>
                        <label className="block text-[10px] font-bold uppercase tracking-widest text-[var(--vora-text-muted)] mb-1">End Date</label>
                        <TextField
                            type="date"
                            value={endDate}
                            onChange={e => setEndDate(e.target.value)}
                        />
                    </div>
                    <div>
                        <label className="block text-[10px] font-bold uppercase tracking-widest text-[var(--vora-text-muted)] mb-1">Feature</label>
                        <SelectField
                            value={feature}
                            onChange={e => { setFeature(e.target.value); setPage(1); }}
                        >
                            <option value="">All features</option>
                            {AI_FEATURE_OPTIONS.map(o => <option key={o.id} value={o.id}>{o.label}</option>)}
                        </SelectField>
                    </div>
                    <div className="flex gap-2">
                        <Button type="submit" variant="primary">Apply filter</Button>
                        <Button type="button" onClick={resetFilters}>Current month</Button>
                    </div>
                </form>

                <div className="grid grid-cols-1 sm:grid-cols-2 lg:grid-cols-4 gap-4">
                    <StatCard
                        label="Tokens sent"
                        value={costTotals.prompt.toLocaleString()}
                    />
                    <StatCard
                        label="Tokens received"
                        value={costTotals.comp.toLocaleString()}
                    />
                    <StatCard
                        label="All tokens"
                        value={costTotals.total.toLocaleString()}
                        tone="info"
                    />
                    <StatCard
                        label="Estimated cost"
                        value={`$${costTotals.cost.toFixed(3)}`}
                        tone="accent"
                        footer={costTotals.unpriced.length > 0
                            ? <p className="text-xs text-[var(--vora-text-muted)]">Not counted, no known price: {costTotals.unpriced.join(', ')}</p>
                            : undefined}
                    />
                </div>

                <div className="vora-card overflow-hidden">
                    <div className="px-5 py-3 border-b border-[var(--vora-border-subtle)]">
                        <h2 className="text-sm font-semibold text-[var(--vora-text-primary)]">Each use</h2>
                    </div>
                    <div className="overflow-x-auto">
                        <table className="w-full text-left max-md:min-w-[40rem]">
                            <thead>
                                <tr className="bg-[var(--vora-bg-sunken)] border-b border-[var(--vora-border-subtle)] text-[11px] uppercase tracking-wider text-[var(--vora-text-muted)]">
                                    <th className="px-5 py-3 font-semibold">When</th>
                                    <th className="px-5 py-3 font-semibold">Feature</th>
                                    <th className="px-5 py-3 font-semibold">Profile</th>
                                    <th className="px-5 py-3 font-semibold">Model</th>
                                    <th className="px-5 py-3 font-semibold text-right">Sent</th>
                                    <th className="px-5 py-3 font-semibold text-right">Received</th>
                                    <th className="px-5 py-3 font-semibold text-right">Total</th>
                                </tr>
                            </thead>
                            <tbody className="divide-y divide-[var(--vora-border-subtle)]">
                                {loading ? (
                                    <tr>
                                        <td colSpan={7} className="p-8 text-center text-[var(--vora-text-muted)]">Loading…</td>
                                    </tr>
                                ) : data?.logs.length === 0 ? (
                                    <tr>
                                        <td colSpan={7} className="p-0">
                                            <EmptyState
                                                title="No usage in this period"
                                                description="Pick other dates above to see earlier use."
                                            />
                                        </td>
                                    </tr>
                                ) : (
                                    data?.logs.map(log => (
                                        <tr key={log.id} className="hover:bg-[var(--vora-bg-sunken)]/50 transition-colors">
                                            <td className="px-5 py-2.5 text-sm text-[var(--vora-text-secondary)]">{new Date(log.timestamp).toLocaleString()}</td>
                                            <td className="px-5 py-2.5 text-sm font-medium text-[var(--vora-text-primary)]">{aiFeatureLabel(log.pluginId)}</td>
                                            <td className="px-5 py-2.5 text-sm font-semibold text-[var(--vora-text-primary)]">
                                                {log.profileName}
                                                {log.profileName === 'System Task' && (
                                                    <span className="ml-2"><HealthBadge tone="info" showDot={false}>Auto</HealthBadge></span>
                                                )}
                                            </td>
                                            <td className="px-5 py-2.5 text-sm text-[var(--vora-text-secondary)] font-mono">{log.modelUsed}</td>
                                            <td className="px-5 py-2.5 text-sm text-[var(--vora-text-secondary)] text-right tabular-nums">{log.promptTokens.toLocaleString()}</td>
                                            <td className="px-5 py-2.5 text-sm text-[var(--vora-text-secondary)] text-right tabular-nums">{log.completionTokens.toLocaleString()}</td>
                                            <td className="px-5 py-2.5 text-sm font-semibold text-[var(--vora-text-primary)] text-right tabular-nums">{log.totalTokens.toLocaleString()}</td>
                                        </tr>
                                    ))
                                )}
                            </tbody>
                        </table>
                    </div>

                    {data && data.logs.length > 0 && (
                        <div className="px-5 py-3 border-t border-[var(--vora-border-subtle)] bg-[var(--vora-bg-sunken)]/40 flex justify-between items-center flex-wrap gap-3">
                            <div className="flex items-center gap-4">
                                <div className="flex items-center gap-2">
                                    <label htmlFor="pageSize" className="text-xs font-semibold text-[var(--vora-text-muted)]">Rows:</label>
                                    <SelectField
                                        id="pageSize"
                                        value={pageSize}
                                        onChange={handlePageSizeChange}
                                        fieldSize="sm" className="w-auto"
                                    >
                                        <option value={10}>10</option>
                                        <option value={25}>25</option>
                                        <option value={50}>50</option>
                                        <option value={100}>100</option>
                                    </SelectField>
                                </div>
                                <span className="text-xs text-[var(--vora-text-muted)]">
                                    Showing {data.totalLogs === 0 ? 0 : (page - 1) * pageSize + 1}–{Math.min(page * pageSize, data.totalLogs)} of {data.totalLogs.toLocaleString()}
                                </span>
                            </div>
                            <div className="flex gap-2">
                                <Button
                                    type="button"
                                    onClick={() => setPage(p => Math.max(1, p - 1))}
                                    disabled={page === 1}
                                    size="xs"
                                >
                                    Previous
                                </Button>
                                <Button
                                    type="button"
                                    onClick={() => setPage(p => p + 1)}
                                    disabled={page * pageSize >= data.totalLogs}
                                    size="xs"
                                >
                                    Next
                                </Button>
                            </div>
                        </div>
                    )}
                </div>
            </div>
        </div>
    );
}
