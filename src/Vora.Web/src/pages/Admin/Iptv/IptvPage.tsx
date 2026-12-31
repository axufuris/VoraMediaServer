import { useState, useEffect, useCallback, useMemo } from 'react';
import { useParams } from 'react-router-dom';
import { iptvAdminService, type IptvPlaylistVM, type IptvChannelKind, type IptvPlaylistRequest } from '../../../api/Iptv/iptvAdminService';
import { iptvEpgAdminService, type IptvEpgSourceVM } from '../../../api/Iptv/iptvEpgAdminService';
import AdminIptvChannelsModal from '../../../components/Admin/IptvChannelsModal';
import IptvPlaylistEditModal from '../../../components/Admin/IptvPlaylistEditModal';
import IptvEpgSourceEditModal from '../../../components/Admin/IptvEpgSourceEditModal';
import IptvEpgDiagnosticsModal from '../../../components/Admin/IptvEpgDiagnosticsModal';
import TunerStatusModal from '../../../components/Admin/Iptv/TunerStatusModal';
import FeatureToggle from '../../../components/Admin/Features/FeatureToggle';
import PageHeader from '../../../components/Admin/Primitives/PageHeader';
import { Modal, ModalHeader } from '../../../components/Common/Modal';
import LiveTvSettings from '../../../components/Admin/Iptv/LiveTvSettings';
import HealthBadge from '../../../components/Admin/Primitives/HealthBadge';
import { COUNTRY_OPTIONS } from '../../../utils/countries';
import { useDialog } from '../../../dialogs';
import { FREE_EPG_SOURCES, FREE_PLAYLISTS } from '../../../utils/iptvPresets';
import { errorDetail } from '../../../utils/apiError';
import IptvSourceFields from '../../../components/Admin/Iptv/IptvSourceFields';
import PlaylistSourceCell from '../../../components/Admin/Iptv/PlaylistSourceCell';
import { emptySourceDraft, missingSourceField, sourceRequestFields, type IptvSourceDraft } from '../../../components/Admin/Iptv/iptvSourceDraft';
import Button from '../../../components/Client/Primitives/Button';
import { SelectField, TextField } from '../../../components/Client/Primitives/Field';
import Checkbox from '../../../components/Admin/Primitives/Checkbox';

interface IptvPageProps {
    kind: IptvChannelKind;
}

function limitLabel(playlist: IptvPlaylistVM): string {
    const limit = playlist.connectionLimit ?? playlist.maxConcurrentStreams;
    if (!limit) return 'Unlimited';
    return playlist.maxConcurrentStreams === 0 ? `${limit} (account)` : String(limit);
}

export default function IptvPage({ kind }: IptvPageProps) {
    const dialog = useDialog();
    const { serverId } = useParams<{ serverId?: string }>();

    const isRadio = kind === 'Radio';
    const pageTitle = isRadio ? 'Internet Radio' : 'Live TV';
    const sourceNoun = isRadio ? 'radio playlist' : 'channel source';
    const sourceNounPlural = isRadio ? 'Radio playlists' : 'Channel sources';
    const playlistDescription = isRadio
        ? 'Where the stations come from: an M3U list or an Xtream Codes account.'
        : 'Where the channels come from: an M3U list, an Xtream Codes account or an HDHomeRun tuner. What is on each channel comes from a TV guide, which you add separately.';
    const filteredFreePlaylists = FREE_PLAYLISTS.filter(p => p.defaultKind === kind);

    const [playlists, setPlaylists] = useState<IptvPlaylistVM[]>([]);
    const [epgSources, setEpgSources] = useState<IptvEpgSourceVM[]>([]);
    const [isLoading, setIsLoading] = useState(true);
    const [isSavingPlaylist, setIsSavingPlaylist] = useState(false);
    const [isSavingEpg, setIsSavingEpg] = useState(false);
    const [refreshingPlaylistIds, setRefreshingPlaylistIds] = useState<Set<string>>(new Set());
    const [refreshingEpgIds, setRefreshingEpgIds] = useState<Set<string>>(new Set());
    const [isRefreshingAllPlaylists, setIsRefreshingAllPlaylists] = useState(false);
    const [isRefreshingAllEpg, setIsRefreshingAllEpg] = useState(false);

    const [playlistQuickAdd, setPlaylistQuickAdd] = useState('');
    const [playlistName, setPlaylistName] = useState('');
    const [sourceDraft, setSourceDraft] = useState<IptvSourceDraft>(emptySourceDraft);
    const [sourceFieldsKey, setSourceFieldsKey] = useState(0);
    const [supportsWebPlayback, setSupportsWebPlayback] = useState(true);
    const [maxConcurrentStreams, setMaxConcurrentStreams] = useState(0);
    const [countryFilter, setCountryFilter] = useState('');
    const [enableHealthCheck, setEnableHealthCheck] = useState(false);

    const [epgQuickAdd, setEpgQuickAdd] = useState('');
    const [epgName, setEpgName] = useState('');
    const [xmlTvUrl, setXmlTvUrl] = useState('');
    const [epgPriority, setEpgPriority] = useState(0);

    const [isChannelsModalOpen, setIsChannelsModalOpen] = useState(false);
    const [selectedPlaylist, setSelectedPlaylist] = useState<IptvPlaylistVM | null>(null);

    const [editingPlaylist, setEditingPlaylist] = useState<IptvPlaylistVM | null>(null);
    const [editingEpgSource, setEditingEpgSource] = useState<IptvEpgSourceVM | null>(null);
    const [showDiagnostics, setShowDiagnostics] = useState(false);
    const [tunerPlaylist, setTunerPlaylist] = useState<IptvPlaylistVM | null>(null);

    const [adding, setAdding] = useState<'playlist' | 'guide' | null>(null);

    const loadData = useCallback(async () => {
        try {
            const [playlistData, epgData] = await Promise.all([
                iptvAdminService.getPlaylists(serverId, kind),
                isRadio ? Promise.resolve([] as IptvEpgSourceVM[]) : iptvEpgAdminService.getSources(serverId)
            ]);
            setPlaylists(playlistData);
            setEpgSources(epgData);
        } catch (error) {
            console.error("Failed to load IPTV data", error);
        } finally {
            setIsLoading(false);
        }
    }, [serverId, kind, isRadio]);

    useEffect(() => {
        loadData();
    }, [loadData]);

    const sortedPlaylists = useMemo(
        () => [...playlists].sort((a, b) => a.name.localeCompare(b.name, undefined, { sensitivity: 'base' })),
        [playlists]
    );

    const sortedEpgSources = useMemo(
        () => [...epgSources].sort((a, b) => a.name.localeCompare(b.name, undefined, { sensitivity: 'base' })),
        [epgSources]
    );

    const handlePlaylistQuickSelect = (e: React.ChangeEvent<HTMLSelectElement>) => {
        const val = e.target.value;
        setPlaylistQuickAdd(val);

        const selected = filteredFreePlaylists.find(p => p.name === val);
        if (selected) {
            setPlaylistName(selected.name);
            setSourceDraft({ ...emptySourceDraft(), m3uUrl: selected.m3u });
            setSourceFieldsKey(k => k + 1);
            setSupportsWebPlayback(selected.supportsWeb);
            setMaxConcurrentStreams(selected.maxConnections);
        }
    };

    const changeSource = (patch: Partial<IptvSourceDraft>) => {
        if ((patch.sourceType === 'Xtream' || patch.sourceType === 'HdHomeRun') && sourceDraft.sourceType !== patch.sourceType) {
            setEnableHealthCheck(false);
        }
        setSourceDraft(current => ({ ...current, ...patch }));
    };

    const playlistRequest = (): IptvPlaylistRequest => ({
        name: playlistName.trim(),
        ...sourceRequestFields(sourceDraft),
        supportsWebPlayback,
        maxConcurrentStreams,
        defaultChannelKind: kind,
        countryFilter: isRadio ? (countryFilter || null) : null,
        enableHealthCheck,
    });

    const missingSource = missingSourceField(sourceDraft, false);

    const handleEpgQuickSelect = (e: React.ChangeEvent<HTMLSelectElement>) => {
        const val = e.target.value;
        setEpgQuickAdd(val);

        const selected = FREE_EPG_SOURCES.find(s => s.name === val);
        if (selected) {
            setEpgName(selected.name);
            setXmlTvUrl(selected.xml);
        }
    };

    const handleAddPlaylist = async () => {
        if (!playlistName.trim() || missingSource) {
            await dialog.alert({ title: "Something is missing", message: missingSource ?? "Give the playlist a name." });
            return;
        }

        setIsSavingPlaylist(true);
        try {
            await iptvAdminService.addPlaylist(playlistRequest(), serverId);
            setPlaylistName('');
            setSourceDraft(emptySourceDraft());
            setSourceFieldsKey(k => k + 1);
            setSupportsWebPlayback(true);
            setMaxConcurrentStreams(0);
            setCountryFilter('');
            setEnableHealthCheck(false);
            setPlaylistQuickAdd('');
            setAdding(null);
            await loadData();
        } catch (error) {
            console.error("Failed to add playlist", error);
            await dialog.alert({ title: "Error", message: errorDetail(error, "Failed to add playlist") });
        } finally {
            setIsSavingPlaylist(false);
        }
    };

    const handleRefreshPlaylist = async (id: string) => {
        setRefreshingPlaylistIds(prev => {
            const next = new Set(prev);
            next.add(id);
            return next;
        });
        try {
            await iptvAdminService.refreshPlaylist(id, serverId);
            await loadData();
        } catch (error) {
            console.error("Failed to refresh playlist", error);
            await dialog.alert({ title: "Error", message: "Failed to trigger playlist refresh." });
        } finally {
            setRefreshingPlaylistIds(prev => {
                const next = new Set(prev);
                next.delete(id);
                return next;
            });
        }
    };

    const handleRefreshAllPlaylists = async () => {
        if (playlists.length === 0 || isRefreshingAllPlaylists) return;
        setIsRefreshingAllPlaylists(true);
        setRefreshingPlaylistIds(new Set(playlists.map(p => p.id)));
        try {
            await Promise.all(playlists.map(p => iptvAdminService.refreshPlaylist(p.id, serverId)));
            await loadData();
        } catch (error) {
            console.error("Failed to refresh all playlists", error);
            await dialog.alert({ title: "Error", message: "One or more playlists failed to refresh. Check the table for details." });
        } finally {
            setRefreshingPlaylistIds(new Set());
            setIsRefreshingAllPlaylists(false);
        }
    };

    const handleDeletePlaylist = async (id: string) => {
        const confirmed = await dialog.confirm({
            title: "Delete source",
            message: "Delete this source and all of its channels?",
            tone: 'danger',
            confirmText: 'Delete'
        });
        if (!confirmed) return;

        try {
            await iptvAdminService.deletePlaylist(id, serverId);
            setPlaylists(prev => prev.filter(p => p.id !== id));
        } catch (error) {
            console.error("Failed to delete playlist", error);
            await dialog.alert({ title: "Error", message: "Failed to delete playlist." });
        }
    };

    const handleAddEpgSource = async () => {
        if (!epgName || !xmlTvUrl) {
            await dialog.alert({ title: "Something is missing", message: "Give the guide a name and an address." });
            return;
        }

        setIsSavingEpg(true);
        try {
            await iptvEpgAdminService.addSource(epgName, xmlTvUrl, epgPriority, serverId);
            setEpgName('');
            setXmlTvUrl('');
            setEpgPriority(0);
            setEpgQuickAdd('');
            setAdding(null);
            await loadData();
        } catch (error) {
            console.error("Failed to add EPG source", error);
            await dialog.alert({ title: "Error", message: "Failed to add the TV guide." });
        } finally {
            setIsSavingEpg(false);
        }
    };

    const handleRefreshEpgSource = async (id: string) => {
        setRefreshingEpgIds(prev => {
            const next = new Set(prev);
            next.add(id);
            return next;
        });
        try {
            await iptvEpgAdminService.refreshSource(id, serverId);
            await loadData();
        } catch (error) {
            console.error("Failed to refresh EPG source", error);
            await dialog.alert({ title: "Error", message: "Failed to refresh the TV guide." });
        } finally {
            setRefreshingEpgIds(prev => {
                const next = new Set(prev);
                next.delete(id);
                return next;
            });
        }
    };

    const handleRefreshAllEpgSources = async () => {
        if (epgSources.length === 0 || isRefreshingAllEpg) return;
        setIsRefreshingAllEpg(true);
        setRefreshingEpgIds(new Set(epgSources.map(s => s.id)));
        try {
            // Refreshing any one source already triggers a global re-sync,
            // so a single call is enough to refresh everything.
            await iptvEpgAdminService.refreshSource(epgSources[0].id, serverId);
            await loadData();
        } catch (error) {
            console.error("Failed to refresh EPG sources", error);
            await dialog.alert({ title: "Error", message: "The guides did not all refresh. The table shows what went wrong." });
        } finally {
            setRefreshingEpgIds(new Set());
            setIsRefreshingAllEpg(false);
        }
    };

    const handleDeleteEpgSource = async (id: string) => {
        const confirmed = await dialog.confirm({
            title: "Delete TV guide",
            message: "Delete this TV guide? Its programmes disappear at the next refresh.",
            tone: 'danger',
            confirmText: 'Delete'
        });
        if (!confirmed) return;

        try {
            await iptvEpgAdminService.deleteSource(id, serverId);
            setEpgSources(prev => prev.filter(s => s.id !== id));
        } catch (error) {
            console.error("Failed to delete EPG source", error);
            await dialog.alert({ title: "Error", message: "Failed to delete the TV guide." });
        }
    };

    if (isLoading) return (
        <div data-vora-page="">
            <PageHeader title={pageTitle} />
            <div className="px-8 max-md:px-4 max-w-7xl mx-auto"><div className="vora-skeleton h-64" /></div>
        </div>
    );

    return (
        <div data-vora-page="">
            <PageHeader
                title={pageTitle}
                description={isRadio ? 'Stations people can listen to, and where they come from.' : 'Where your channels and TV guide come from.'}
            />

            <div className="px-8 max-md:px-4 pt-6 pb-10 max-w-7xl mx-auto">
                <FeatureToggle
                    featureKey={isRadio ? 'internetRadio' : 'liveTv'}
                    label={`Enable ${pageTitle}`}
                    description={isRadio
                        ? 'When it is off, radio is gone from every app. Your playlists are kept.'
                        : 'When it is off, Live TV and DVR are gone from every app. Your channel sources and guides are kept.'}
                    unavailableHint={isRadio
                        ? 'People do not see it yet: add a radio playlist below first.'
                        : 'People do not see it yet: add a channel source below first.'}
                    serverId={serverId}
                />

                <section className="vora-card overflow-hidden mb-10">
                    <div className="bg-[var(--vora-bg-sunken)] px-5 py-3 border-b border-[var(--vora-border-subtle)] flex justify-between items-center max-md:flex-col max-md:items-start max-md:gap-3">
                        <span className="text-xs text-[var(--vora-text-muted)] font-bold uppercase tracking-widest">
                            {sourceNounPlural} ({playlists.length})
                        </span>
                        <div className="flex items-center gap-2 max-md:flex-wrap">
                            <Button
                                type="button"
                                onClick={handleRefreshAllPlaylists}
                                disabled={playlists.length === 0 || isRefreshingAllPlaylists}
                                size="xs"
                            >
                                {isRefreshingAllPlaylists ? 'Refreshing all…' : 'Refresh all'}
                            </Button>
                            <Button type="button" onClick={() => setAdding('playlist')} variant="primary" size="xs">Add a {sourceNoun}</Button>
                        </div>
                    </div>
                    <div className="overflow-x-auto">
                        <table className="w-full text-left max-md:min-w-[56rem]">
                            <thead className="bg-[var(--vora-bg-sunken)] border-b border-[var(--vora-border-subtle)] text-[11px] uppercase tracking-wider text-[var(--vora-text-muted)]">
                                <tr>
                                    <th className="px-4 py-3 font-semibold w-1/4">Name</th>
                                    <th className="px-4 py-3 font-semibold w-1/4">Source</th>
                                    <th className="px-4 py-3 font-semibold">Channels</th>
                                    <th className="px-4 py-3 font-semibold">Limit</th>
                                    <th className="px-4 py-3 font-semibold">Last refreshed</th>
                                    <th className="px-4 py-3 font-semibold text-right">Actions</th>
                                </tr>
                            </thead>
                            <tbody className="divide-y divide-[var(--vora-border-subtle)]">
                                {sortedPlaylists.map(p => (
                                    <tr key={p.id} className="hover:bg-[var(--vora-bg-sunken)]/40 transition-colors">
                                        <td className="px-4 py-3 align-top">
                                            <div className="flex flex-wrap items-center gap-2 font-semibold text-[var(--vora-text-primary)]">
                                                {p.name}
                                                {!p.supportsWebPlayback && <HealthBadge tone="neutral" showDot={false}>Apps only</HealthBadge>}
                                                {p.enableHealthCheck && <HealthBadge tone="ok">Checked nightly</HealthBadge>}
                                            </div>
                                            {p.lastError && (
                                                <div className="text-[var(--vora-danger-text)] text-xs mt-1.5 bg-[var(--vora-danger-soft)] p-1.5 rounded border border-[var(--vora-danger-500)]/20">
                                                    <span className="font-bold">Error:</span> {p.lastError}
                                                </div>
                                            )}
                                        </td>
                                        <td className="px-4 py-3 align-top"><PlaylistSourceCell playlist={p} /></td>
                                        <td className="px-4 py-3 text-[var(--vora-text-secondary)] align-top tabular-nums">{p.channels?.length || 0}</td>
                                        <td className="px-4 py-3 text-[var(--vora-text-secondary)] align-top">{limitLabel(p)}</td>
                                        <td className="px-4 py-3 text-[var(--vora-text-secondary)] align-top text-xs">{p.lastSyncedAt ? new Date(p.lastSyncedAt).toLocaleString() : <span className="italic text-[var(--vora-text-disabled)]">never</span>}</td>
                                        <td className="px-4 py-3 text-right align-top">
                                            <div className="flex justify-end gap-1.5">
                                                <Button
                                                    type="button"
                                                    onClick={() => { setSelectedPlaylist(p); setIsChannelsModalOpen(true); }}
                                                    size="xs"
                                                >
                                                    Channels
                                                </Button>
                                                {p.sourceType === 'HdHomeRun' && (
                                                    <Button
                                                        type="button"
                                                        onClick={() => setTunerPlaylist(p)}
                                                        size="xs"
                                                    >
                                                        Tuners
                                                    </Button>
                                                )}
                                                <Button
                                                    type="button"
                                                    onClick={() => setEditingPlaylist(p)}
                                                    size="xs"
                                                >
                                                    Edit
                                                </Button>
                                                <Button
                                                    type="button"
                                                    onClick={() => handleRefreshPlaylist(p.id)}
                                                    disabled={refreshingPlaylistIds.has(p.id)}
                                                    size="xs"
                                                >
                                                    {refreshingPlaylistIds.has(p.id) ? 'Refreshing…' : 'Refresh'}
                                                </Button>
                                                <Button
                                                    type="button"
                                                    onClick={() => handleDeletePlaylist(p.id)}
                                                    variant="danger-soft" size="xs"
                                                >
                                                    Delete
                                                </Button>
                                            </div>
                                        </td>
                                    </tr>
                                ))}
                                {playlists.length === 0 && (
                                    <tr><td colSpan={6} className="px-4 py-8 text-center text-[var(--vora-text-muted)]">No {sourceNounPlural.toLowerCase()} yet.</td></tr>
                                )}
                            </tbody>
                        </table>
                    </div>
                </section>

                {!isRadio && (
                <>
                <section className="vora-card overflow-hidden mb-10">
                    <div className="bg-[var(--vora-bg-sunken)] px-5 py-3 border-b border-[var(--vora-border-subtle)] flex justify-between items-center max-md:flex-col max-md:items-start max-md:gap-3">
                        <span className="text-xs text-[var(--vora-text-muted)] font-bold uppercase tracking-widest">TV guides ({epgSources.length})</span>
                        <div className="flex items-center gap-2 max-md:flex-wrap">
                            <Button
                                type="button"
                                onClick={() => setShowDiagnostics(true)}
                                size="xs"
                            >
                                Channels without a guide
                            </Button>
                            <Button
                                type="button"
                                onClick={handleRefreshAllEpgSources}
                                disabled={epgSources.length === 0 || isRefreshingAllEpg}
                                size="xs"
                            >
                                {isRefreshingAllEpg ? 'Refreshing all…' : 'Refresh all'}
                            </Button>
                            <Button type="button" onClick={() => setAdding('guide')} variant="primary" size="xs">Add a TV guide</Button>
                        </div>
                    </div>
                    <div className="overflow-x-auto">
                        <table className="w-full text-left max-md:min-w-[56rem]">
                            <thead className="bg-[var(--vora-bg-sunken)] border-b border-[var(--vora-border-subtle)] text-[11px] uppercase tracking-wider text-[var(--vora-text-muted)]">
                                <tr>
                                    <th className="px-4 py-3 font-semibold w-1/4">Name</th>
                                    <th className="px-4 py-3 font-semibold w-1/3">Address</th>
                                    <th className="px-4 py-3 font-semibold">Order</th>
                                    <th className="px-4 py-3 font-semibold">Last refreshed</th>
                                    <th className="px-4 py-3 font-semibold text-right">Actions</th>
                                </tr>
                            </thead>
                            <tbody className="divide-y divide-[var(--vora-border-subtle)]">
                                {sortedEpgSources.map(s => (
                                    <tr key={s.id} className="hover:bg-[var(--vora-bg-sunken)]/40 transition-colors">
                                        <td className="px-4 py-3 align-top">
                                            <div className="flex items-center gap-2 font-semibold text-[var(--vora-text-primary)]">
                                                {s.name}
                                                {!s.isActive && <HealthBadge tone="neutral" showDot={false}>Disabled</HealthBadge>}
                                            </div>
                                            {s.lastError && (
                                                <div className="text-[var(--vora-danger-text)] text-xs mt-1.5 bg-[var(--vora-danger-soft)] p-1.5 rounded border border-[var(--vora-danger-500)]/20">
                                                    <span className="font-bold">Error:</span> {s.lastError}
                                                </div>
                                            )}
                                        </td>
                                        <td className="px-4 py-3 text-[var(--vora-text-secondary)] text-sm align-top font-mono break-all">{s.xmlTvUrl}</td>
                                        <td className="px-4 py-3 text-[var(--vora-text-secondary)] align-top tabular-nums">{s.priority}</td>
                                        <td className="px-4 py-3 text-[var(--vora-text-secondary)] align-top text-xs">{s.lastSyncedAt ? new Date(s.lastSyncedAt).toLocaleString() : <span className="italic text-[var(--vora-text-disabled)]">never</span>}</td>
                                        <td className="px-4 py-3 text-right align-top">
                                            <div className="flex justify-end gap-1.5">
                                                <Button
                                                    type="button"
                                                    onClick={() => setEditingEpgSource(s)}
                                                    size="xs"
                                                >
                                                    Edit
                                                </Button>
                                                <Button
                                                    type="button"
                                                    onClick={() => handleRefreshEpgSource(s.id)}
                                                    disabled={refreshingEpgIds.has(s.id)}
                                                    size="xs"
                                                >
                                                    {refreshingEpgIds.has(s.id) ? 'Refreshing…' : 'Refresh'}
                                                </Button>
                                                <Button
                                                    type="button"
                                                    onClick={() => handleDeleteEpgSource(s.id)}
                                                    variant="danger-soft" size="xs"
                                                >
                                                    Delete
                                                </Button>
                                            </div>
                                        </td>
                                    </tr>
                                ))}
                                {epgSources.length === 0 && (
                                    <tr><td colSpan={5} className="px-4 py-8 text-center text-[var(--vora-text-muted)]">No TV guides yet. Without one, channels show no programmes.</td></tr>
                                )}
                            </tbody>
                        </table>
                    </div>
                </section>

                </>
                )}

                <LiveTvSettings isRadio={isRadio} serverId={serverId} />
            </div>

            <Modal
                isOpen={adding === 'playlist'}
                onClose={() => setAdding(null)}
                size="3xl"
                surface="light"
                closeOnBackdropClick={false}
                overlayPadding="p-6 max-md:p-3"
                cardClassName="p-6 max-md:p-4"
                label={`Add a ${sourceNoun}`}
            >
                <ModalHeader title={`Add a ${sourceNoun}`} onClose={() => setAdding(null)} closeDisabled={isSavingPlaylist} bordered={false} surface="light" />
                <p className="mb-5 text-sm text-[var(--vora-text-secondary)]">{playlistDescription}</p>

                {filteredFreePlaylists.length > 0 && (
                    <div className="mb-5">
                        <label className="block text-xs font-bold uppercase tracking-widest text-[var(--vora-text-muted)] mb-1.5">Start from a free one</label>
                        <SelectField
                            value={playlistQuickAdd}
                            onChange={handlePlaylistQuickSelect}
                        >
                            <option value="">Choose one to fill in the form…</option>
                            {filteredFreePlaylists.map(p => (
                                <option key={p.name} value={p.name}>{p.name}</option>
                            ))}
                        </SelectField>
                    </div>
                )}

                <div className="mb-4">
                    <label htmlFor={`iptv-add-${kind}-name`} className="block text-xs font-bold uppercase tracking-widest text-[var(--vora-text-muted)] mb-1.5">Name</label>
                    <TextField
                        id={`iptv-add-${kind}-name`}
                        type="text"
                        value={playlistName}
                        onChange={e => setPlaylistName(e.target.value)}
                        className="md:max-w-md"
                        placeholder={isRadio ? 'e.g. Top 100 Radio' : 'e.g. US — IPTV Org'}
                    />
                </div>

                <div className="mb-5">
                    <IptvSourceFields
                        key={sourceFieldsKey}
                        idPrefix={`iptv-add-${kind}`}
                        kind={kind}
                        draft={sourceDraft}
                        onChange={changeSource}
                        onTest={() => iptvAdminService.testConnection(playlistRequest(), undefined, serverId)}
                    />
                </div>

                <div className="grid grid-cols-1 md:grid-cols-2 gap-4 mb-5">
                    <label className="flex items-center gap-3 cursor-pointer bg-[var(--vora-bg-sunken)] p-3 rounded-md border border-[var(--vora-border-subtle)] select-none">
                        <Checkbox
                            checked={supportsWebPlayback}
                            onChange={e => setSupportsWebPlayback(e.target.checked)}
                        />
                        <div className="flex flex-col">
                            <span className="text-sm font-semibold text-[var(--vora-text-primary)]">Plays in a web browser</span>
                            <span className="text-xs text-[var(--vora-text-muted)]">Untick it if these streams only play in the apps.</span>
                        </div>
                    </label>

                    <div className="bg-[var(--vora-bg-sunken)] p-3 rounded-md border border-[var(--vora-border-subtle)] flex items-center justify-between gap-3">
                        <div className="flex flex-col min-w-0">
                            <span className="text-sm font-semibold text-[var(--vora-text-primary)]">Streams at once</span>
                            <span className="text-xs text-[var(--vora-text-muted)]">How many your provider or tuner allows. 0 = no limit, or the account's own limit with Xtream Codes.</span>
                        </div>
                        <TextField
                            type="number"
                            min={0}
                            value={maxConcurrentStreams}
                            onChange={e => setMaxConcurrentStreams(parseInt(e.target.value) || 0)}
                            className="w-20 text-center font-semibold"
                        />
                    </div>
                </div>

                <label className="flex items-center gap-3 cursor-pointer bg-[var(--vora-bg-sunken)] p-3 rounded-md border border-[var(--vora-border-subtle)] select-none mb-5">
                    <Checkbox
                        checked={enableHealthCheck}
                        onChange={e => setEnableHealthCheck(e.target.checked)}
                    />
                    <div className="flex flex-col">
                        <span className="text-sm font-semibold text-[var(--vora-text-primary)]">Hide channels that do not work</span>
                        <span className="text-xs text-[var(--vora-text-muted)]">Checks every channel each night. A big paid provider may block a server that does this, so leave it off there.</span>
                    </div>
                </label>

                {isRadio && (
                    <div className="mb-5">
                        <label className="block text-xs font-bold uppercase tracking-widest text-[var(--vora-text-muted)] mb-1.5">Country</label>
                        <SelectField
                            value={countryFilter}
                            onChange={e => setCountryFilter(e.target.value)}
                        >
                            <option value="">All countries</option>
                            {COUNTRY_OPTIONS.map(c => (
                                <option key={c.code} value={c.code}>{c.name} ({c.code})</option>
                            ))}
                        </SelectField>
                        <span className="text-xs text-[var(--vora-text-muted)] mt-1.5 block">People only see stations from this country.</span>
                    </div>
                )}

                <div className="flex justify-end">
                    <Button
                        type="button"
                        onClick={handleAddPlaylist}
                        disabled={isSavingPlaylist || !playlistName.trim() || missingSource !== null}
                        variant="primary"
                    >
                        {isSavingPlaylist ? 'Adding…' : 'Add'}
                    </Button>
                </div>
            </Modal>

            <Modal
                isOpen={adding === 'guide'}
                onClose={() => setAdding(null)}
                size="3xl"
                surface="light"
                closeOnBackdropClick={false}
                overlayPadding="p-6 max-md:p-3"
                cardClassName="p-6 max-md:p-4"
                label={'Add a TV guide'}
            >
                <ModalHeader title={'Add a TV guide'} onClose={() => setAdding(null)} closeDisabled={isSavingEpg} bordered={false} surface="light" />
                <p className="mb-5 text-sm text-[var(--vora-text-secondary)]">A TV guide says what is on each channel. One guide can cover the channels of several sources, because Vora matches them by channel. When two guides cover the same channel, the lowest order number wins.</p>

                <div className="mb-5">
                    <label className="block text-xs font-bold uppercase tracking-widest text-[var(--vora-text-muted)] mb-1.5">Start from a free one</label>
                    <SelectField
                        value={epgQuickAdd}
                        onChange={handleEpgQuickSelect}
                    >
                        <option value="">Choose one to fill in the form…</option>
                        {FREE_EPG_SOURCES.map(s => (
                            <option key={s.name} value={s.name}>{s.name}</option>
                        ))}
                    </SelectField>
                </div>

                <div className="grid grid-cols-1 md:grid-cols-3 gap-4 mb-5">
                    <div>
                        <label className="block text-xs font-bold uppercase tracking-widest text-[var(--vora-text-muted)] mb-1.5">Name</label>
                        <TextField type="text" value={epgName} onChange={e => setEpgName(e.target.value)} placeholder="e.g. US Sports Bundle" />
                    </div>
                    <div>
                        <label className="block text-xs font-bold uppercase tracking-widest text-[var(--vora-text-muted)] mb-1.5">Address (XMLTV)</label>
                        <TextField type="text" value={xmlTvUrl} onChange={e => setXmlTvUrl(e.target.value)} className="font-mono" placeholder="https://…" />
                    </div>
                    <div>
                        <label className="block text-xs font-bold uppercase tracking-widest text-[var(--vora-text-muted)] mb-1.5">Order (lowest first)</label>
                        <TextField type="number" value={epgPriority} onChange={e => setEpgPriority(parseInt(e.target.value) || 0)} className="text-center font-semibold" />
                    </div>
                </div>

                <div className="flex justify-end">
                    <Button
                        type="button"
                        onClick={handleAddEpgSource}
                        disabled={isSavingEpg || !epgName || !xmlTvUrl}
                        variant="primary"
                    >
                        {isSavingEpg ? 'Adding…' : 'Add'}
                    </Button>
                </div>
            </Modal>

            {selectedPlaylist && (
                <AdminIptvChannelsModal
                    isOpen={isChannelsModalOpen}
                    onClose={() => { setIsChannelsModalOpen(false); setSelectedPlaylist(null); }}
                    playlistName={selectedPlaylist.name}
                    channels={selectedPlaylist.channels || []}
                    serverId={serverId}
                    onChannelToggled={loadData}
                />
            )}

            {editingPlaylist && (
                <IptvPlaylistEditModal
                    isOpen={true}
                    onClose={() => setEditingPlaylist(null)}
                    playlist={editingPlaylist}
                    serverId={serverId}
                    onSaved={loadData}
                />
            )}

            {editingEpgSource && (
                <IptvEpgSourceEditModal
                    isOpen={true}
                    onClose={() => setEditingEpgSource(null)}
                    source={editingEpgSource}
                    serverId={serverId}
                    onSaved={loadData}
                />
            )}

            {tunerPlaylist && (
                <TunerStatusModal
                    isOpen={true}
                    onClose={() => setTunerPlaylist(null)}
                    playlistId={tunerPlaylist.id}
                    playlistName={tunerPlaylist.name}
                    serverId={serverId}
                />
            )}

            {showDiagnostics && (
                <IptvEpgDiagnosticsModal
                    isOpen={true}
                    onClose={() => setShowDiagnostics(false)}
                    serverId={serverId}
                />
            )}
        </div>
    );
}
