import { useState, useEffect, Fragment } from 'react';
import { useParams } from 'react-router-dom';
import { historyService, type HistoryDelivery, type HistorySessionDto } from '../../api/Media/historyService';
import { libraryService, type LibrarySummary } from '../../api/Media/libraryService';
import { userService, type UserVM } from '../../api/Users/userService';
import PageHeader from '../../components/Admin/Primitives/PageHeader';
import { formatTime, parseServerDate } from '../../utils/serverTime';
import { episodeCode as seasonEpisodeCode } from '../../utils/seasonLabel';
import { DynamicRangePill } from '../../components/Media/DynamicRangePill';
import { effectiveDynamicRange } from '../../utils/dynamicRange';
import Button from '../../components/Client/Primitives/Button';
import IconButton from '../../components/Client/Primitives/IconButton';
import { SelectField, TextField } from '../../components/Client/Primitives/Field';
import Segmented from '../../components/Admin/Primitives/Segmented';
import HistoryRow from '../../components/History/HistoryRow';
import { useHistoryRemoval } from '../../components/History/useHistoryRemoval';

interface DecisionLogEntry {
    Reason?: string;
    [key: string]: unknown;
}

function StrategyTag({ strategy }: { strategy: string }) {
    const tone =
        strategy === 'Transcode' ? 'bg-[var(--vora-accent-500)] text-[var(--vora-accent-contrast)]' :
        strategy === 'Remux' || strategy === 'Copy' ? 'bg-[var(--vora-warning-500)] text-[var(--vora-text-primary)]' :
        'bg-[var(--vora-border-strong)] text-[var(--vora-text-primary)]';
    const label =
        strategy === 'Transcode' ? 'TR' :
        strategy === 'Remux' || strategy === 'Copy' ? 'DS' :
        'DP';
    return (
        <span title={strategy} className={`px-1 py-0.5 rounded text-[9px] font-bold leading-none ${tone}`}>
            {label}
        </span>
    );
}

// Resolution text for the watch-history Player column: "4K → 1080p"
// when transcoding changed it, else the active form (or "" when
// unknown). The dynamic range rides alongside as a DynamicRangePill.
function historyIsTranscoding(row: HistorySessionDto): boolean {
    return (row.videoStrategy?.toLowerCase().includes('transcode')
        || row.audioStrategy?.toLowerCase().includes('transcode')) ?? false;
}

function formatHistoryResolution(row: HistorySessionDto): string {
    const res = (r: string | undefined) => r === '2160p' ? '4K' : r ?? '';
    const source = res(row.sourceResolution);
    const output = res(row.outputResolution);
    if (historyIsTranscoding(row) && source && output && source !== output) {
        return `${source} → ${output}`;
    }
    return output || source;
}

function HistoryQualityCell({ row }: { row: HistorySessionDto }) {
    const resolution = formatHistoryResolution(row);
    const hdr = effectiveDynamicRange(row.sourceHdrType, row.outputHdrType, historyIsTranscoding(row));
    return (
        <div className="flex items-center gap-1.5">
            {resolution && <span className="text-[var(--vora-text-muted)] text-[10px]">{resolution}</span>}
            <DynamicRangePill hdrType={hdr} />
        </div>
    );
}

const ALL_DELIVERIES: HistoryDelivery[] = ['DirectPlay', 'DirectStream', 'Transcode'];

function ProfileName({ row, primary }: { row: HistorySessionDto; primary: boolean }) {
    const showAccount = !!row.accountName && row.accountName.localeCompare(row.userName, undefined, { sensitivity: 'accent' }) !== 0;
    return (
        <div className="flex flex-col">
            <span className={primary ? 'font-semibold text-[var(--vora-text-primary)]' : 'text-[var(--vora-text-secondary)]'}>{row.userName}</span>
            {showAccount && <span className="text-[11px] font-normal text-[var(--vora-text-muted)]" title="Account">{row.accountName}</span>}
        </div>
    );
}

function NetworkCell({ ipAddress, location, muted = false }: { ipAddress: string; location?: string | null; muted?: boolean }) {
    return (
        <div className="flex flex-col">
            <span className={`font-mono text-xs ${muted ? 'text-[var(--vora-text-muted)]' : 'text-[var(--vora-text-secondary)]'}`}>{ipAddress}</span>
            {location && <span className="max-w-[200px] truncate text-[11px] text-[var(--vora-text-muted)]" title={location}>{location}</span>}
        </div>
    );
}

const episodeCode = (row: HistorySessionDto): string | null =>
    row.seasonNumber != null && row.episodeNumber != null
        ? seasonEpisodeCode(row.seasonNumber, row.episodeNumber, row.endEpisodeNumber)
        : null;

const entryTitle = (row: HistorySessionDto): string => row.showTitle ? `${row.showTitle} · ${episodeLine(row)}` : row.title;

const playIds = (row: HistorySessionDto): string[] => row.subSessions?.length ? row.subSessions.map(sub => sub.id) : [row.id];

const episodeLine = (row: HistorySessionDto): string =>
    [episodeCode(row), row.title].filter(Boolean).join(' · ');

function CompletionIcon({ percent }: { percent: number }) {
    if (percent >= 90) {
        return <div className="w-3.5 h-3.5 rounded-full bg-[var(--vora-success-500)] mx-auto" title="Completed" />;
    }
    if (percent >= 40) {
        return (
            <div className="w-3.5 h-3.5 rounded-full border border-[var(--vora-border-strong)] mx-auto relative overflow-hidden" title="In progress">
                <div className="absolute left-0 top-0 bottom-0 w-1/2 bg-[var(--vora-warning-500)]" />
            </div>
        );
    }
    return <div className="w-3.5 h-3.5 rounded-full border-2 border-[var(--vora-border-strong)] mx-auto" title="Barely watched" />;
}

const STREAM_KINDS = [
    { value: 'directPlay', label: 'As it is' },
    { value: 'directStream', label: 'Repackaged' },
    { value: 'transcode', label: 'Converted' },
] as const;

export default function HistoryPage() {
    const { serverId } = useParams<{ serverId?: string }>();
    const [data, setData] = useState<HistorySessionDto[]>([]);
    const [total, setTotal] = useState(0);
    const [page, setPage] = useState(1);
    const [loading, setLoading] = useState(true);
    const [expandedRows, setExpandedRows] = useState<Set<string>>(new Set());
    const [refreshTrigger, setRefreshTrigger] = useState(0);

    const [libraries, setLibraries] = useState<LibrarySummary[]>([]);
    const [activeLibraryIds, setActiveLibraryIds] = useState<Set<string>>(new Set());

    const [accounts, setAccounts] = useState<UserVM[]>([]);
    const [selectedProfileId, setSelectedProfileId] = useState('');
    const [streamFilters, setStreamFilters] = useState({ directPlay: true, directStream: true, transcode: true });
    const [search, setSearch] = useState('');
    const [pageSize, setPageSize] = useState(25);

    useEffect(() => {
        let isMounted = true;
        libraryService.getLibraries(serverId).then(libs => {
            if (isMounted) {
                setLibraries(libs);
                setActiveLibraryIds(new Set(libs.map(l => l.id)));
            }
        }).catch(console.error);
        return () => { isMounted = false; };
    }, [serverId]);

    useEffect(() => {
        let isMounted = true;
        userService.getAllUsers(serverId).then(users => {
            if (isMounted) setAccounts(users);
        }).catch(console.error);
        return () => { isMounted = false; };
    }, [serverId]);

    const deliveries: HistoryDelivery[] = [
        ...(streamFilters.directPlay ? ['DirectPlay' as const] : []),
        ...(streamFilters.directStream ? ['DirectStream' as const] : []),
        ...(streamFilters.transcode ? ['Transcode' as const] : []),
    ];
    const deliveryKey = deliveries.join(',');
    const libraryKey = libraries.length > 0 && activeLibraryIds.size < libraries.length
        ? Array.from(activeLibraryIds).sort().join(',')
        : '';
    const nothingSelected = deliveries.length === 0 || (libraries.length > 0 && activeLibraryIds.size === 0);

    useEffect(() => {
        if (nothingSelected) {
            setData([]);
            setTotal(0);
            setLoading(false);
            return;
        }

        let isMounted = true;
        setLoading(true);
        const selectedDeliveries = ALL_DELIVERIES.filter(d => deliveryKey.split(',').includes(d));

        const fetchHistory = async () => {
            try {
                const response = await historyService.getHistory({
                    page,
                    pageSize,
                    search,
                    profileId: selectedProfileId,
                    libraryIds: libraryKey ? libraryKey.split(',') : undefined,
                    deliveries: selectedDeliveries.length < ALL_DELIVERIES.length ? selectedDeliveries : undefined,
                }, serverId);
                if (isMounted && response.data.length === 0 && page > 1) {
                    setPage(page - 1);
                } else if (isMounted) {
                    setData(response.data);
                    setTotal(response.total);
                }
            } catch (error) {
                console.error('Failed to fetch history:', error);
            } finally {
                if (isMounted) setLoading(false);
            }
        };

        fetchHistory();
        return () => { isMounted = false; };
    }, [page, pageSize, search, selectedProfileId, libraryKey, deliveryKey, nothingSelected, refreshTrigger, serverId]);

    const removal = useHistoryRemoval('watch', ids => historyService.removeHistory(ids, serverId), () => setRefreshTrigger(prev => prev + 1));

    const pageCount = Math.max(1, Math.ceil(total / pageSize));
    const firstShown = total === 0 ? 0 : (page - 1) * pageSize + 1;
    const lastShown = Math.min(total, page * pageSize);

    const toggleStream = (key: 'directPlay' | 'directStream' | 'transcode') => {
        setStreamFilters(p => ({ ...p, [key]: !p[key] }));
        setPage(1);
    };

    const toggleLibrary = (id: string) => {
        const next = new Set(activeLibraryIds);
        if (next.has(id)) next.delete(id);
        else next.add(id);
        setActiveLibraryIds(next);
        setPage(1);
    };

    const toggleRow = (id: string) => {
        const newSet = new Set(expandedRows);
        if (newSet.has(id)) newSet.delete(id);
        else newSet.add(id);
        setExpandedRows(newSet);
    };

    const formatLocalDate = (isoString: string) => {
        if (!isoString) return '';
        const d = parseServerDate(isoString);
        if (!d) return '';
        return `${(d.getMonth() + 1).toString().padStart(2, '0')}-${d.getDate().toString().padStart(2, '0')}-${d.getFullYear()}`;
    };

    const formatLocalTime = (isoString: string) => {
        if (!isoString) return '';
        return formatTime(isoString);
    };

    const renderStreamDetails = (row: HistorySessionDto) => (
        <div className="flex flex-col gap-1 text-[11px]">
            <div className="flex items-center gap-1.5">
                <StrategyTag strategy={row.strategy} />
                <span className="text-[var(--vora-text-muted)] font-bold uppercase w-7 text-[9px]">ALL</span>
                <span className="text-[var(--vora-text-secondary)]">{row.strategy}</span>
            </div>

            <div className="flex items-center gap-1.5">
                <StrategyTag strategy={row.videoStrategy} />
                <span className="text-[var(--vora-text-muted)] font-bold uppercase w-7 text-[9px]">VID</span>
                <span className="text-[var(--vora-text-secondary)] flex items-center gap-1">
                    {row.videoStrategy === 'Transcode' ? (
                        <>
                            <span>{row.originalVideoCodec?.toUpperCase() || 'SOURCE'}</span>
                            <span className="text-[var(--vora-text-disabled)]">→</span>
                            <span>{row.videoCodec?.toUpperCase() || 'UNK'}</span>
                        </>
                    ) : (
                        <span>{row.originalVideoCodec?.toUpperCase() || row.videoCodec?.toUpperCase() || 'UNKNOWN'}</span>
                    )}
                </span>
            </div>

            <div className="flex items-center gap-1.5">
                <StrategyTag strategy={row.audioStrategy} />
                <span className="text-[var(--vora-text-muted)] font-bold uppercase w-7 text-[9px]">AUD</span>
                <span className="text-[var(--vora-text-secondary)] flex items-center gap-1 flex-wrap">
                    {row.audioStrategy === 'Transcode' ? (
                        <>
                            <span>{row.originalAudioCodec?.toUpperCase() || 'SOURCE'}</span>
                            {row.originalAudioChannels !== undefined && <span className="px-1 py-0.5 bg-[var(--vora-bg-sunken)] text-[var(--vora-text-secondary)] text-[9px] font-bold rounded">{row.originalAudioChannels}ch</span>}
                            <span className="text-[var(--vora-text-disabled)]">→</span>
                            <span>{row.audioCodec?.toUpperCase() || 'UNK'}</span>
                            {row.targetAudioChannels !== undefined && <span className="px-1 py-0.5 bg-[var(--vora-info-soft)] text-[var(--vora-info-text)] text-[9px] font-bold rounded">{row.targetAudioChannels}ch</span>}
                        </>
                    ) : (
                        <>
                            <span>{row.originalAudioCodec?.toUpperCase() || row.audioCodec?.toUpperCase() || 'UNKNOWN'}</span>
                            {(row.targetAudioChannels ?? row.originalAudioChannels) !== undefined && <span className="px-1 py-0.5 bg-[var(--vora-bg-sunken)] text-[var(--vora-text-secondary)] text-[9px] font-bold rounded">{(row.targetAudioChannels ?? row.originalAudioChannels)}ch</span>}
                        </>
                    )}
                </span>
            </div>

            {row.subtitleStrategy && row.subtitleStrategy !== 'None' && (
                <div className="flex items-center gap-1.5">
                    <StrategyTag strategy={row.subtitleStrategy === 'BurnIn' ? 'Transcode' : 'DirectPlay'} />
                    <span className="text-[var(--vora-text-muted)] font-bold uppercase w-7 text-[9px]">SUB</span>
                    <span className="text-[var(--vora-text-secondary)]">
                        {row.subtitleStrategy === 'BurnIn' ? (
                            <>
                                <span>{row.originalSubtitleCodec?.toUpperCase() || 'SOURCE'}</span>
                                <span className="text-[var(--vora-text-disabled)] mx-1">→</span>
                                <span>Burn-in</span>
                            </>
                        ) : (
                            <span>{row.originalSubtitleCodec?.toUpperCase() || 'UNKNOWN'}</span>
                        )}
                    </span>
                </div>
            )}

            {row.strategy !== 'DirectPlay' && row.decisionLog && (
                <div className="mt-1.5 pt-1.5 border-t border-[var(--vora-border-subtle)] flex flex-col gap-0.5">
                    {(() => {
                        try {
                            const logs = JSON.parse(row.decisionLog) as DecisionLogEntry[];
                            const firstLog = logs[0];
                            if (!firstLog || !firstLog.Reason) return null;

                            const reasons: string[] = firstLog.Reason.split('. ').filter(r => r.trim().length > 0);

                            return reasons.map((r, i) => (
                                <span key={i} className="text-[var(--vora-accent-text)] text-[10px] font-medium whitespace-normal leading-tight flex gap-1">
                                    <span className="opacity-60">•</span>
                                    <span>{r.trim()}{r.endsWith('.') ? '' : '.'}</span>
                                </span>
                            ));
                        } catch (error) {
                            console.error('Failed to parse decision log JSON:', error);
                            return <span className="text-[var(--vora-accent-text)] text-[10px]">{row.decisionLog}</span>;
                        }
                    })()}
                </div>
            )}
        </div>
    );


    return (
        <div data-vora-page="">
            <PageHeader
                title="Watch History"
                description="Everything that was played, by whom, and how. Press + to see sittings that were grouped together."
                actions={
                    <Button type="button" onClick={() => setRefreshTrigger(prev => prev + 1)}>
                        <svg className="w-4 h-4" fill="none" stroke="currentColor" viewBox="0 0 24 24"><path strokeLinecap="round" strokeLinejoin="round" strokeWidth={2} d="M4 4v5h.582m15.356 2A8.001 8.001 0 004.582 9m0 0H9m11 11v-5h-.581m0 0a8.003 8.003 0 01-15.357-2m15.357 2H15" /></svg>
                        Refresh
                    </Button>
                }
            />

            <div className="p-8 max-md:p-4 space-y-4">
                <div className="vora-card p-4 flex flex-wrap items-center gap-x-6 gap-y-3">
                    <SelectField
                        aria-label="Profile"
                        value={selectedProfileId}
                        onChange={(e) => { setSelectedProfileId(e.target.value); setPage(1); }}
                        className="w-auto"
                    >
                        <option value="">All profiles</option>
                        {accounts.filter(account => account.profiles.length > 0).map(account => (
                            <optgroup key={account.id} label={account.displayName}>
                                {account.profiles.map(profile => <option key={profile.id} value={profile.id}>{profile.name}</option>)}
                            </optgroup>
                        ))}
                    </SelectField>

                    <div className="flex items-center gap-2.5 max-md:flex-col max-md:items-start">
                        <span aria-hidden="true" className="shrink-0 text-xs text-[var(--vora-text-muted)]">Libraries</span>
                        <Segmented
                            label="Libraries"
                            value={[...activeLibraryIds]}
                            onSelect={toggleLibrary}
                            options={libraries.map(lib => ({ value: lib.id, label: lib.name }))}
                        />
                    </div>

                    <div className="flex items-center gap-2.5 max-md:flex-col max-md:items-start">
                        <span aria-hidden="true" className="shrink-0 text-xs text-[var(--vora-text-muted)]">How it played</span>
                        <Segmented
                            label="How it played"
                            value={STREAM_KINDS.filter(kind => streamFilters[kind.value]).map(kind => kind.value)}
                            onSelect={toggleStream}
                            options={STREAM_KINDS}
                        />
                    </div>

                    <div className="flex items-center gap-2 max-md:w-full">
                        <TextField
                            type="text"
                            value={search}
                            onChange={(e) => { setSearch(e.target.value); setPage(1); }}
                            placeholder="Search…"
                            className="w-64"
                        />
                    </div>
                </div>

                <div className="flex justify-between items-center text-xs text-[var(--vora-text-muted)]">
                    <div className="flex items-center gap-2">
                        <span>Show</span>
                        <SelectField aria-label="Entries per page" value={pageSize} onChange={(e) => { setPageSize(Number(e.target.value)); setPage(1); }} fieldSize="sm" className="w-auto">
                            <option value={25}>25</option>
                            <option value={50}>50</option>
                            <option value={100}>100</option>
                        </SelectField>
                        <span>entries per page</span>
                    </div>
                </div>

                <div className="vora-card overflow-hidden">
                    <div className="overflow-x-auto min-h-[500px]">
                        <table className="w-full text-left text-sm whitespace-nowrap">
                            <thead className="bg-[var(--vora-bg-sunken)] border-b border-[var(--vora-border-subtle)] text-[var(--vora-text-muted)] text-[11px] uppercase tracking-wider">
                                <tr>
                                    <th className="px-4 py-3 font-semibold">When</th>
                                    <th className="px-4 py-3 font-semibold">Who</th>
                                    <th className="w-1/3 px-4 py-3 font-semibold">Title</th>
                                    <th className="px-4 py-3 font-semibold">Device</th>
                                    <th className="px-4 py-3 font-semibold">How it played</th>
                                    <th className="px-4 py-3 text-right font-semibold">Watched</th>
                                    <th className="px-4 py-3 text-center font-semibold">Finished</th>
                                    <th className="px-3 py-3" aria-label="Remove" />
                                </tr>
                            </thead>
                            <tbody className="divide-y divide-[var(--vora-border-subtle)]">
                                {loading ? (
                                    <tr><td colSpan={8} className="px-4 py-12 text-center text-[var(--vora-text-muted)]">Loading history…</td></tr>
                                ) : data.length === 0 ? (
                                    <tr><td colSpan={8} className="px-4 py-12 text-center text-[var(--vora-text-muted)]">No matching history found.</td></tr>
                                ) : (
                                    data.map(row => (
                                        <Fragment key={row.id}>
                                            <HistoryRow entry={{ title: entryTitle(row), ids: playIds(row) }} removal={removal} className="hover:bg-[var(--vora-bg-sunken)]/40 transition-colors">
                                                <td className="px-4 py-2.5">
                                                    <div className="flex items-center gap-2">
                                                        {row.isGrouped ? (
                                                            <IconButton
                                                                type="button"
                                                                onClick={() => toggleRow(row.id)}
                                                                shape="square" className="h-6 w-6"
                                                            >
                                                                {expandedRows.has(row.id) ? '−' : '+'}
                                                            </IconButton>
                                                        ) : <span className="w-4 inline-block" />}
                                                        <div className="flex flex-col">
                                                            <span className="text-[var(--vora-text-primary)] tabular-nums">{formatLocalDate(row.date)}</span>
                                                            <span className="text-[var(--vora-text-muted)] text-[11px] tabular-nums">{formatLocalTime(row.startedAt)} – {formatLocalTime(row.stoppedAt)}</span>
                                                        </div>
                                                    </div>
                                                </td>
                                                <td className="px-4 py-2.5">
                                                    <ProfileName row={row} primary={true} />
                                                    <NetworkCell ipAddress={row.ipAddress} location={row.location} />
                                                </td>
                                                <td className="px-4 py-2.5 font-medium">
                                                    {row.showTitle ? (
                                                        <div className="max-w-[260px]">
                                                            <span className="block text-[var(--vora-text-primary)] truncate" title={row.showTitle}>{row.showTitle}</span>
                                                            <div className="text-[11px] font-normal text-[var(--vora-text-muted)] truncate" title={row.title}>
                                                                {episodeLine(row)}
                                                            </div>
                                                        </div>
                                                    ) : (
                                                        <span className="text-[var(--vora-text-primary)] truncate max-w-[260px] inline-block align-bottom" title={row.title}>{row.title}</span>
                                                    )}
                                                </td>
                                                <td className="px-4 py-2.5">
                                                    <div className="flex max-w-[14rem] flex-col">
                                                        <span className="truncate text-[var(--vora-text-secondary)]" title={row.player}>{row.player}</span>
                                                        <span className="truncate text-[11px] text-[var(--vora-text-muted)]">{[row.product, row.platform].filter(part => part && part !== row.player).join(' · ')}</span>
                                                        <span className="text-[11px] tabular-nums text-[var(--vora-text-muted)]">{(row.bandwidthKbps / 1000).toFixed(1)} Mbps</span>
                                                        <HistoryQualityCell row={row} />
                                                    </div>
                                                </td>
                                                <td className="px-4 py-2.5">
                                                    {renderStreamDetails(row)}
                                                </td>
                                                <td className="px-4 py-2.5 text-right tabular-nums text-[var(--vora-text-secondary)]">
                                                    {row.durationMinutes}m
                                                    {row.pausedMinutes > 0 && <span className="block text-[11px] text-[var(--vora-text-muted)]">{row.pausedMinutes}m paused</span>}
                                                </td>
                                                <td className="px-4 py-2.5"><CompletionIcon percent={row.percentComplete} /></td>
                                            </HistoryRow>

                                            {row.isGrouped && expandedRows.has(row.id) && row.subSessions?.map(sub => (
                                                <HistoryRow key={sub.id} entry={{ title: entryTitle(sub), ids: [sub.id] }} removal={removal} className="bg-[var(--vora-bg-sunken)]/40 hover:bg-[var(--vora-bg-sunken)]/70 transition-colors border-l-2 border-l-[var(--vora-border-strong)]">
                                                    <td className="px-4 py-2 pl-10">
                                                        <div className="flex flex-col">
                                                            <span className="text-[var(--vora-text-secondary)] tabular-nums">{formatLocalDate(sub.date)}</span>
                                                            <span className="text-[var(--vora-text-muted)] text-[11px] tabular-nums">{formatLocalTime(sub.startedAt)} – {formatLocalTime(sub.stoppedAt)}</span>
                                                        </div>
                                                    </td>
                                                    <td className="px-4 py-2">
                                                        <ProfileName row={sub} primary={false} />
                                                        <NetworkCell ipAddress={sub.ipAddress} location={sub.location} muted />
                                                    </td>
                                                    <td className="px-4 py-2 text-[var(--vora-text-secondary)]">
                                                        <span className="truncate max-w-[220px] inline-block align-bottom" title={sub.title}>{sub.title}</span>
                                                    </td>
                                                    <td className="px-4 py-2">
                                                        <div className="flex max-w-[14rem] flex-col">
                                                            <span className="truncate text-[var(--vora-text-secondary)]" title={sub.player}>{sub.player}</span>
                                                            <span className="truncate text-[11px] text-[var(--vora-text-muted)]">{[sub.product, sub.platform].filter(part => part && part !== sub.player).join(' · ')}</span>
                                                            <span className="text-[11px] tabular-nums text-[var(--vora-text-muted)]">{(sub.bandwidthKbps / 1000).toFixed(1)} Mbps</span>
                                                            <HistoryQualityCell row={sub} />
                                                        </div>
                                                    </td>
                                                    <td className="px-4 py-2">{renderStreamDetails(sub)}</td>
                                                    <td className="px-4 py-2 text-right tabular-nums text-[var(--vora-text-muted)]">
                                                        {sub.durationMinutes}m
                                                        {sub.pausedMinutes > 0 && <span className="block text-[11px] text-[var(--vora-text-muted)]">{sub.pausedMinutes}m paused</span>}
                                                    </td>
                                                    <td className="px-4 py-2"><CompletionIcon percent={sub.percentComplete} /></td>
                                                </HistoryRow>
                                            ))}
                                        </Fragment>
                                    ))
                                )}
                            </tbody>
                        </table>
                    </div>
                </div>

                <nav aria-label="Watch history pages" className="flex flex-wrap items-center justify-between gap-3 text-xs text-[var(--vora-text-muted)]">
                    <span className="tabular-nums">{total === 0 ? 'No sessions' : `Showing ${firstShown}–${lastShown} of ${total}`}</span>
                    <div className="flex items-center gap-2">
                        <Button
                            type="button"
                            onClick={() => setPage(p => Math.max(1, p - 1))}
                            disabled={page <= 1 || loading}
                            size="xs"
                        >
                            Previous
                        </Button>
                        <span className="tabular-nums">Page {Math.min(page, pageCount)} of {pageCount}</span>
                        <Button
                            type="button"
                            onClick={() => setPage(p => Math.min(pageCount, p + 1))}
                            disabled={page >= pageCount || loading}
                            size="xs"
                        >
                            Next
                        </Button>
                    </div>
                </nav>
            </div>
            {removal.menu}
        </div>
    );
}
