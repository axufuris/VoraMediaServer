import { useState, useEffect, Fragment } from 'react';
import { useParams } from 'react-router-dom';
import { type UserProfileHistoryDto, type UserVM, userService } from '../../api/Users/userService';
import { StorageKeys } from '../../utils/storageKeys';
import { profileIdForServer, userIdForServer } from '../../api/client';
import { formatTime, parseServerDate } from '../../utils/serverTime';
import { seasonEpisodeLabel } from '../../utils/seasonLabel';
import Chip from '../../components/Client/Primitives/Chip';
import IconButton from '../../components/Client/Primitives/IconButton';
import Button from '../../components/Client/Primitives/Button';
import ScrollStrip from '../../components/Client/Primitives/ScrollStrip';
import { TabStrip } from '../../components/Client/Primitives/Tabs';
import { SelectField, TextField } from '../../components/Client/Primitives/Field';
import HistoryRow from '../../components/History/HistoryRow';
import { useHistoryRemoval } from '../../components/History/useHistoryRemoval';
import { isGroupOpen, toggleGroup } from '../../components/History/openGroups';

const entryTitle = (row: UserProfileHistoryDto): string => {
    if (row.type !== 'Episode' || !row.tvShowTitle) return row.title;
    const code = row.seasonNumber != null && row.episodeNumber != null
        ? seasonEpisodeLabel(row.seasonNumber, row.episodeNumber, { endEpisodeNumber: row.endEpisodeNumber })
        : null;
    return [row.tvShowTitle, code, row.title].filter(Boolean).join(' · ');
};

const playIds = (row: UserProfileHistoryDto): string[] => row.subSessions?.length ? row.subSessions.map(sub => sub.sessionId) : [row.sessionId];

export default function ProfileHistoryPage() {
    const { serverId } = useParams<{ serverId?: string }>();
    const [data, setData] = useState<UserProfileHistoryDto[]>([]);
    const [loading, setLoading] = useState(true);
    const [totalItems, setTotalItems] = useState(0);
    const [canRemove, setCanRemove] = useState(false);
    const [expandedRows, setExpandedRows] = useState<Set<string>>(new Set());

    const userId = userIdForServer(serverId);
    const activeProfileId = profileIdForServer(serverId);
    const isServerAdmin = localStorage.getItem(StorageKeys.isServerAdmin) === 'true';

    const [userAccount, setUserAccount] = useState<UserVM | null>(null);
    const [selectedProfileId, setSelectedProfileId] = useState<string | null>(activeProfileId);
    const [typeFilter, setTypeFilter] = useState('All');
    const [search, setSearch] = useState('');
    const [page, setPage] = useState(1);
    const [pageSize, setPageSize] = useState(25);
    const [refreshTrigger, setRefreshTrigger] = useState(0);

    useEffect(() => {
        if (userId && isServerAdmin) {
            userService.getUserAccount(userId, serverId).then(setUserAccount).catch(console.error);
        }
    }, [userId, isServerAdmin, serverId]);

    useEffect(() => {
        let isMounted = true;
        if (!userId) return;

        const showLoading = window.setTimeout(() => setLoading(true), 0);

        userService.getPlayHistory(userId, selectedProfileId, page, pageSize, search, typeFilter, serverId)
            .then(res => {
                window.clearTimeout(showLoading);
                if (isMounted && res.data.length === 0 && page > 1) {
                    setPage(page - 1);
                } else if (isMounted) {
                    setData(res.data);
                    setTotalItems(res.total);
                    setCanRemove(res.canRemove !== false);
                    setLoading(false);
                }
            })
            .catch(err => {
                window.clearTimeout(showLoading);
                console.error(err);
                if (isMounted) setLoading(false);
            });

        return () => {
            isMounted = false;
            window.clearTimeout(showLoading);
        };
    }, [userId, selectedProfileId, page, pageSize, search, typeFilter, serverId, refreshTrigger]);

    const removalMenu = useHistoryRemoval(
        'watch',
        ids => userId ? userService.removePlayHistory(userId, ids, serverId) : Promise.resolve({ removed: 0, stillPlaying: 0 }),
        () => setRefreshTrigger(prev => prev + 1),
    );
    const removal = canRemove ? removalMenu : null;

    const formatLocalDate = (iso?: string) => {
        if (!iso) return '';
        const d = parseServerDate(iso);
        if (!d) return '';
        return `${(d.getMonth() + 1).toString().padStart(2, '0')}-${d.getDate().toString().padStart(2, '0')}-${d.getFullYear()}`;
    };

    const formatLocalTime = (iso?: string) => {
        if (!iso) return <span className="text-[var(--vora-accent-text)] font-bold text-xs uppercase">Playing</span>;
        return formatTime(iso);
    };

    const formatDuration = (mins: number) => {
        if (!mins) return '--';
        const h = Math.floor(mins / 60);
        const m = mins % 60;
        return h > 0 ? `${h}h ${m}m` : `${m}m`;
    };

    const totalPages = Math.ceil(totalItems / pageSize) || 1;

    return (
        <div className="p-8 pt-12 max-md:p-4 max-md:pt-6 min-h-full text-[var(--vora-text-secondary)] font-sans">
            <h1 className="text-3xl max-md:text-2xl font-bold text-[var(--vora-text-primary)] mb-8 max-md:mb-5 border-b border-[var(--vora-border-subtle)] pb-4">Play History</h1>

            {isServerAdmin && userAccount?.profiles && (
                <div className="mb-6">
                    <h3 className="text-xs font-bold text-[var(--vora-text-disabled)] uppercase tracking-widest mb-3">Viewing History For</h3>
                    <ScrollStrip className="flex gap-3 pb-2">
                        {userAccount.profiles.map(p => (
                            <Chip size="lg" selected={selectedProfileId === p.id}
                                key={p.id}
                                onClick={() => { setSelectedProfileId(p.id); setPage(1); }}
                            >
                                {p.profileImageUrl && <img src={p.profileImageUrl} alt="" className="w-5 h-5 rounded-full object-cover" />}
                                {p.name}
                            </Chip>
                        ))}
                        <Chip size="lg" selected={selectedProfileId === null}
                            onClick={() => { setSelectedProfileId(null); setPage(1); }}
                        >
                            All Profiles
                        </Chip>
                    </ScrollStrip>
                </div>
            )}

            <div className="flex flex-wrap justify-between items-center gap-4 mb-4">
                <TabStrip tabs={['All', 'Movies', 'TV Shows'].map(type => ({ key: type, label: type }))} active={typeFilter} onChange={type => { setTypeFilter(type); setPage(1); }} />

                <div className="flex items-center gap-3 max-md:w-full">
                    <TextField
                        type="text"
                        placeholder="Search history..."
                        value={search}
                        onChange={(e) => { setSearch(e.target.value); setPage(1); }}
                        className="w-64 max-md:w-auto max-md:min-w-0 max-md:flex-1"
                    />
                    <SelectField value={pageSize} onChange={(e) => { setPageSize(Number(e.target.value)); setPage(1); }}>
                        <option value={25}>25 / page</option>
                        <option value={50}>50 / page</option>
                        <option value={100}>100 / page</option>
                    </SelectField>
                </div>
            </div>

            <div className="bg-[var(--vora-bg-canvas)] rounded-lg shadow-[var(--vora-shadow-overlay)] overflow-hidden border border-[var(--vora-border-subtle)]">
                <div className="overflow-x-auto min-h-[500px]">
                    <table className="w-full text-left text-sm whitespace-nowrap">
                        <thead className="bg-[var(--vora-bg-sunken)] text-[var(--vora-text-muted)] font-semibold border-b border-[var(--vora-border-subtle)]">
                            <tr>
                                <th className="px-5 py-4 w-40">Date</th>
                                {isServerAdmin && selectedProfileId === null && <th className="px-5 py-4">Profile</th>}
                                <th className="px-5 py-4 w-1/3">Media Item</th>
                                <th className="px-5 py-4 text-center">Year</th>
                                <th className="px-5 py-4">Type</th>
                                <th className="px-5 py-4 text-center">Rating</th>
                                <th className="px-5 py-4 text-right">Paused</th>
                                <th className="px-5 py-4 text-right">Duration</th>
                                <th className="px-5 py-4 text-right">Started</th>
                                <th className="px-5 py-4 text-right">Stopped</th>
                                {canRemove && <th className="px-3 py-4" aria-label="Remove" />}
                            </tr>
                        </thead>
                        <tbody className="divide-y divide-[var(--vora-border-subtle)]">
                            {loading ? (
                                <tr><td colSpan={11} className="px-5 py-12 text-center text-[var(--vora-text-disabled)]">Loading history...</td></tr>
                            ) : data.length === 0 ? (
                                <tr><td colSpan={11} className="px-5 py-12 text-center text-[var(--vora-text-disabled)]">No play history found.</td></tr>
                            ) : (
                                data.map((row) => (
                                    <Fragment key={row.sessionId}>
                                        <HistoryRow entry={{ title: entryTitle(row), ids: playIds(row) }} removal={removal} className="vora-row-interactive">
                                            <td className="px-5 py-3 text-[var(--vora-text-muted)] font-medium flex items-center gap-2">
                                                {row.isGrouped ? (
                                                    <IconButton shape="square" surface="raised" onClick={() => setExpandedRows(open => toggleGroup(open, playIds(row)))} className="h-5 w-5 text-xs">
                                                        {isGroupOpen(expandedRows, playIds(row)) ? '-' : '+'}
                                                    </IconButton>
                                                ) : <span className="w-4"></span>}
                                                {formatLocalDate(row.timeStarted)}
                                            </td>
                                            {isServerAdmin && selectedProfileId === null && (
                                                <td className="px-5 py-3 font-bold text-[var(--vora-text-secondary)]">{row.profileName}</td>
                                            )}
                                            <td className="px-5 py-3">
                                                <div className="flex flex-col">
                                                    <span className="font-bold text-[var(--vora-text-primary)] text-[15px]">
                                                        {row.type === 'Episode' ? row.tvShowTitle : row.title}
                                                    </span>
                                                    {row.type === 'Episode' && (
                                                        <span className="text-xs font-semibold text-[var(--vora-text-disabled)] mt-0.5">
                                                            {row.seasonNumber != null && row.episodeNumber != null && `${seasonEpisodeLabel(row.seasonNumber, row.episodeNumber, { endEpisodeNumber: row.endEpisodeNumber })} - `}{row.title}
                                                        </span>
                                                    )}
                                                </div>
                                            </td>
                                            <td className="px-5 py-3 text-center text-[var(--vora-text-muted)]">{row.releaseYear || '--'}</td>
                                            <td className="px-5 py-3">
                                                <span className={`px-2 py-1 rounded text-[10px] font-bold uppercase tracking-wider ${row.type === 'Movie' ? 'bg-[var(--vora-info-soft)] text-[var(--vora-info-text)] border border-[color-mix(in_srgb,var(--vora-info-500)_40%,transparent)]' : 'bg-[var(--vora-success-soft)] text-[var(--vora-success-text)] border border-[color-mix(in_srgb,var(--vora-success-500)_40%,transparent)]'}`}>
                                                    {row.type}
                                                </span>
                                            </td>
                                            <td className="px-5 py-3 text-center">
                                                {row.contentRating ? <span className="text-xs font-bold text-[var(--vora-text-muted)] border border-[var(--vora-border-subtle)] px-1.5 py-0.5 rounded">{row.contentRating}</span> : <span className="text-[var(--vora-text-muted)]">--</span>}
                                            </td>
                                            <td className="px-5 py-3 text-right text-[var(--vora-text-disabled)]">{row.pausedMinutes > 0 ? `${row.pausedMinutes}m` : '--'}</td>
                                            <td className="px-5 py-3 text-right text-[var(--vora-text-muted)]">{formatDuration(row.durationMinutes)}</td>
                                            <td className="px-5 py-3 text-right text-[var(--vora-text-secondary)] font-medium">{formatLocalTime(row.timeStarted)}</td>
                                            <td className="px-5 py-3 text-right text-[var(--vora-text-muted)]">{formatLocalTime(row.timeStopped)}</td>
                                        </HistoryRow>

                                        {row.isGrouped && isGroupOpen(expandedRows, playIds(row)) && row.subSessions?.map((sub) => (
                                            <HistoryRow key={sub.sessionId} entry={{ title: entryTitle(sub), ids: [sub.sessionId] }} removal={removal} className="bg-[var(--vora-bg-sunken)] vora-row-interactive border-l-4 border-l-[var(--vora-border-strong)]">
                                                <td className="px-5 py-3 pl-11 text-[var(--vora-text-disabled)]">{formatLocalDate(sub.timeStarted)}</td>
                                                {isServerAdmin && selectedProfileId === null && (
                                                    <td className="px-5 py-3 text-[var(--vora-text-disabled)]">{sub.profileName}</td>
                                                )}
                                                <td className="px-5 py-3">
                                                    <div className="flex flex-col">
                                                        <span className="font-semibold text-[var(--vora-text-muted)] text-sm">
                                                            {sub.type === 'Episode' ? sub.tvShowTitle : sub.title}
                                                        </span>
                                                        {sub.type === 'Episode' && (
                                                            <span className="text-xs font-semibold text-[var(--vora-text-muted)] mt-0.5">
                                                                {sub.seasonNumber != null && sub.episodeNumber != null && `${seasonEpisodeLabel(sub.seasonNumber, sub.episodeNumber, { endEpisodeNumber: sub.endEpisodeNumber })} - `}{sub.title}
                                                            </span>
                                                        )}
                                                    </div>
                                                </td>
                                                <td className="px-5 py-3 text-center text-[var(--vora-text-disabled)]">{sub.releaseYear || '--'}</td>
                                                <td className="px-5 py-3">
                                                    <span className={`px-2 py-1 rounded text-[10px] font-bold uppercase tracking-wider opacity-60 ${sub.type === 'Movie' ? 'bg-[var(--vora-info-soft)] text-[var(--vora-info-text)]' : 'bg-[var(--vora-success-soft)] text-[var(--vora-success-text)]'}`}>
                                                        {sub.type}
                                                    </span>
                                                </td>
                                                <td className="px-5 py-3 text-center">
                                                    {sub.contentRating ? <span className="text-xs font-bold text-[var(--vora-text-muted)] border border-[var(--vora-border-subtle)] px-1.5 py-0.5 rounded">{sub.contentRating}</span> : <span className="text-[var(--vora-text-muted)]">--</span>}
                                                </td>
                                                <td className="px-5 py-3 text-right text-[var(--vora-text-muted)]">{sub.pausedMinutes > 0 ? `${sub.pausedMinutes}m` : '--'}</td>
                                                <td className="px-5 py-3 text-right text-[var(--vora-text-disabled)]">{formatDuration(sub.durationMinutes)}</td>
                                                <td className="px-5 py-3 text-right text-[var(--vora-text-muted)] font-medium">{formatLocalTime(sub.timeStarted)}</td>
                                                <td className="px-5 py-3 text-right text-[var(--vora-text-disabled)]">{formatLocalTime(sub.timeStopped)}</td>
                                            </HistoryRow>
                                        ))}
                                    </Fragment>
                                ))
                            )}
                        </tbody>
                    </table>
                </div>

                {!loading && data.length > 0 && (
                    <div className="p-4 border-t border-[var(--vora-border-subtle)] bg-[var(--vora-bg-sunken)] flex justify-between items-center">
                        <div className="text-sm text-[var(--vora-text-disabled)] font-medium">
                            Showing {(page - 1) * pageSize + 1} to {Math.min(page * pageSize, totalItems)} of {totalItems} entries
                        </div>
                        <div className="flex rounded overflow-hidden text-sm border border-[var(--vora-border-subtle)] shadow-[var(--vora-shadow-sm)]">
                            <Button variant="secondary" size="xs" disabled={page === 1} onClick={() => setPage(1)}>First</Button>
                            <Button variant="secondary" size="xs" disabled={page === 1} onClick={() => setPage(p => Math.max(1, p - 1))}>Previous</Button>
                            <div className="px-4 py-1.5 bg-[var(--vora-accent-500)] text-[var(--vora-accent-contrast)] font-bold border-r border-[var(--vora-border-subtle)]">Page {page} of {totalPages}</div>
                            <Button variant="secondary" size="xs" disabled={page >= totalPages} onClick={() => setPage(p => Math.min(totalPages, p + 1))}>Next</Button>
                            <Button variant="secondary" size="xs" disabled={page >= totalPages} onClick={() => setPage(totalPages)}>Last</Button>
                        </div>
                    </div>
                )}
            </div>
            {removal?.menu}
        </div>
    );
}