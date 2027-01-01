import { useCallback, useEffect, useMemo, useState } from 'react';
import { playlistTileArt } from '../../../utils/playlistArt';
import { useNavigate, useParams } from 'react-router-dom';
import { playlistService, type PlaylistSummaryVM, type SharedPlaylistsVM } from '../../../api/Collections/playlistService';
import { smartPlaylistService, type SmartPlaylistSummaryVM, type PlaylistMediaType } from '../../../api/Music/smartPlaylistService';
import MediaCard from '../../../components/Client/Primitives/MediaCard';
import MediaGrid from '../../../components/Client/Primitives/MediaGrid';
import { useDialog } from '../../../dialogs';
import { useSidebarItems } from '../../../layouts/sidebarItems';
import { isReadingPlaylist, offeredReadingTypes, READING_PLAYLIST_TYPES, type ReadingPlaylistType } from '../../../utils/playlistTypes';
import { serverVault } from '../../../utils/serverVault';
import SmartPlaylistEditorModal from './SmartPlaylistEditorModal';
import PageHeader from '../../../components/Client/Primitives/PageHeader';
import Tabs from '../../../components/Client/Primitives/Tabs';
import EmptyState from '../../../components/Client/Primitives/EmptyState';
import Button from '../../../components/Client/Primitives/Button';
import Chip from '../../../components/Client/Primitives/Chip';
import CloseButton from '../../../components/Client/Primitives/CloseButton';
import { Modal } from '../../../components/Common/Modal';
import { TextArea, TextField } from '../../../components/Client/Primitives/Field';

type TypeFilter = 'video' | 'music' | ReadingPlaylistType;

const READING_CHOICES: Record<ReadingPlaylistType, { icon: string; example: string }> = {
    Books: { icon: '📖', example: 'e.g. Summer reading' },
    Audiobooks: { icon: '🎧', example: 'e.g. Road trip' },
    Comics: { icon: '💥', example: 'e.g. Reading order' },
};

// Yours or everyone else's. Not persisted: like any library, it opens on your
// own, and remembering the Shared tab would need a new localStorage key.
type Scope = 'yours' | 'shared';

// Kept for the browser session only, like the Home tabs, so Back from a music
// playlist returns to Music while a new visit opens on Movies & Shows.
const TAB_STORAGE_KEY = 'playlists_active_tab';

const readSavedTab = (): TypeFilter => {
    try {
        const saved = window.sessionStorage.getItem(TAB_STORAGE_KEY);
        return saved === 'music' ? 'music' : READING_PLAYLIST_TYPES.find(type => type === saved) ?? 'video';
    } catch {
        return 'video';
    }
};

interface PlaylistsPageProps {
    embedded?: boolean;
    // Pins the list to one media type and hides the type filter, for hosts that
    // are already scoped (the Music page shows only music playlists).
    lockedType?: TypeFilter;
    // Where a playlist opens. Left out, it goes to its own page; the Music tab
    // passes this so a music playlist opens inside the tab, the way a mix does.
    onOpenPlaylist?: (kind: 'Playlist' | 'SmartPlaylist', id: string) => void;
    // Bumped by a host that keeps this list mounted while a playlist is open in
    // front of it, so one made, renamed or deleted there shows on the way back.
    refreshKey?: number;
}

export default function PlaylistsPage({ embedded = false, lockedType, onOpenPlaylist, refreshKey = 0 }: PlaylistsPageProps) {
    const dialog = useDialog();
    const { serverId } = useParams<{ serverId?: string }>();
    const navigate = useNavigate();

    const open = (kind: 'Playlist' | 'SmartPlaylist', id: string) => {
        if (onOpenPlaylist) {
            onOpenPlaylist(kind, id);
            return;
        }
        const path = kind === 'Playlist' ? 'playlist' : 'smart-playlist';
        navigate(serverId ? `/server/${serverId}/${path}/${id}` : `/${path}/${id}`);
    };
    const [playlists, setPlaylists] = useState<PlaylistSummaryVM[]>([]);
    const [smartPlaylists, setSmartPlaylists] = useState<SmartPlaylistSummaryVM[]>([]);
    const [shared, setShared] = useState<SharedPlaylistsVM>({ manual: [], smart: [] });
    const [scope, setScope] = useState<Scope>('yours');
    const [loading, setLoading] = useState(true);

    const [savedTab, setActiveTab] = useState<TypeFilter>(readSavedTab);
    const { items: sidebarItems } = useSidebarItems();
    const readingTypes = useMemo(() => {
        const shownServerId = serverId ?? serverVault.getActiveServerId() ?? undefined;
        const libraryTypes = sidebarItems.filter(item => item.type === 'library' && item.serverId === shownServerId).map(item => item.mediaType);
        const playlistTypes = [...playlists, ...smartPlaylists, ...shared.manual, ...shared.smart].map(playlist => playlist.mediaType);
        return offeredReadingTypes(libraryTypes, playlistTypes);
    }, [serverId, sidebarItems, playlists, smartPlaylists, shared]);
    const savedReadingType = READING_PLAYLIST_TYPES.find(type => type === savedTab);
    const activeTab = lockedType ?? (savedReadingType && !readingTypes.includes(savedReadingType) ? 'video' : savedTab);

    const [chooserOpen, setChooserOpen] = useState(false);
    const [smartEditorType, setSmartEditorType] = useState<PlaylistMediaType | null>(null);
    const [manualCreatorType, setManualCreatorType] = useState<PlaylistMediaType | null>(null);
    const [newName, setNewName] = useState('');
    const [newDescription, setNewDescription] = useState('');
    const [isSubmitting, setIsSubmitting] = useState(false);

    useEffect(() => {
        try { window.sessionStorage.setItem(TAB_STORAGE_KEY, savedTab); } catch { /* ignore */ }
    }, [savedTab]);

    const loadSmart = () => {
        smartPlaylistService.list(serverId)
            .then(setSmartPlaylists)
            .catch(err => { console.error(err); setSmartPlaylists([]); });
    };

    useEffect(() => {
        let cancelled = false;
        Promise.all([
            playlistService.getPlaylists(serverId),
            smartPlaylistService.list(serverId).catch(() => [] as SmartPlaylistSummaryVM[]),
            // Failing independently: a server that cannot list shared playlists
            // still shows the profile its own.
            playlistService.getShared(serverId).catch((): SharedPlaylistsVM => ({ manual: [], smart: [] }))
        ]).then(([pls, smarts, sharedByOthers]) => {
            if (cancelled) return;
            setPlaylists(pls);
            setSmartPlaylists(smarts);
            setShared(sharedByOthers);
        }).finally(() => { if (!cancelled) setLoading(false); });
        return () => { cancelled = true; };
    }, [serverId, refreshKey]);

    const handleManualCreate = async (e: React.SyntheticEvent) => {
        e.preventDefault();
        if (!newName.trim() || !manualCreatorType) return;

        setIsSubmitting(true);
        try {
            const { id } = await playlistService.createPlaylist(newName, newDescription, manualCreatorType, serverId);
            open('Playlist', id);
        } catch (error) {
            console.error('Failed to create playlist:', error);
            await dialog.alert('Failed to create playlist. Check console for details.');
            setIsSubmitting(false);
        }
    };

    const handleDelete = async (e: React.MouseEvent, id: string, name: string) => {
        e.stopPropagation();
        if (await dialog.confirm(`Are you absolutely sure you want to delete the playlist "${name}"?`)) {
            try {
                await playlistService.deletePlaylist(id, serverId);
                setPlaylists(prev => prev.filter(p => p.id !== id));
            } catch (error) {
                console.error('Failed to delete playlist', error);
                await dialog.alert('Failed to delete playlist.');
            }
        }
    };

    const matchesTab = useCallback((mediaType: PlaylistMediaType): boolean =>
        activeTab === 'music'
            ? mediaType === 'Music'
            : activeTab !== 'video'
            ? mediaType === activeTab
            : mediaType === 'Movies' || mediaType === 'Shows' || mediaType === 'Mixed'
    , [activeTab]);

    const visiblePlaylists = useMemo(() => playlists.filter(p => matchesTab(p.mediaType)), [playlists, matchesTab]);

    const visibleSmart = useMemo(() => smartPlaylists.filter(sp => matchesTab(sp.mediaType)), [smartPlaylists, matchesTab]);

    const visibleSharedManual = useMemo(() => shared.manual.filter(p => matchesTab(p.mediaType)), [shared.manual, matchesTab]);
    const visibleSharedSmart = useMemo(() => shared.smart.filter(sp => matchesTab(sp.mediaType)), [shared.smart, matchesTab]);

    if (loading) {
        return (
            <div className="min-h-full pb-16">
                {!embedded && <PageHeader title="My Playlists" subtitle="Curated by you, by us, and by smart rules." />}
                <div className="px-8 max-md:px-4">
                    <div className="vora-skeleton mb-6 h-10 w-64" />
                    <div className="grid grid-cols-2 gap-6 md:grid-cols-4 lg:grid-cols-6">
                        {Array.from({ length: 6 }, (_, i) => <div key={i} className="vora-skeleton aspect-square" />)}
                    </div>
                </div>
            </div>
        );
    }

    const emptyState = visiblePlaylists.length === 0 && visibleSmart.length === 0;

    const newAction = (
        <Button variant="primary"
            type="button"
            onClick={() => setChooserOpen(true)}
        >
            <svg width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2.25"><line x1="12" y1="5" x2="12" y2="19" /><line x1="5" y1="12" x2="19" y2="12" /></svg>
            New
        </Button>
    );

    // The media type filters both Yours and Shared. In the Music tab the type is
    // already fixed, so it doesn't show.
    const typeFilter = lockedType ? null : (
        <div className="flex flex-wrap items-center gap-2" role="group" aria-label="Media type">
            {[
                { key: 'video' as const, label: 'Movies & Shows' },
                { key: 'music' as const, label: 'Music' },
                ...readingTypes.map(type => ({ key: type, label: type })),
            ].map(t => (
                <Chip size="sm"
                    key={t.key}
                    type="button"
                    onClick={() => setActiveTab(t.key)}
                    selected={activeTab === t.key}
                    aria-pressed={activeTab === t.key}
                >
                    {t.label}
                </Chip>
            ))}
        </div>
    );

    return (
        <div className="min-h-full pb-16">
            {embedded ? (
                <div className="flex flex-wrap items-center gap-3 px-8 max-md:px-4 pt-4">
                    {typeFilter}
                    <div className="ml-auto">{newAction}</div>
                </div>
            ) : (
                <>
                    <PageHeader title="My Playlists" subtitle="Curated by you, by us, and by smart rules." actions={newAction} />
                    {typeFilter && <div className="px-8 max-md:px-4 pb-4">{typeFilter}</div>}
                </>
            )}

            <div className="px-8 max-md:px-4">
                <Tabs<Scope>
                    tabs={[
                        { key: 'yours', label: 'Yours' },
                        { key: 'shared', label: 'Shared' },
                    ]}
                    active={scope}
                    onChange={setScope}
                    className="mb-6"
                />

                {scope === 'shared' ? (
                    <SharedPlaylists
                        manual={visibleSharedManual}
                        smart={visibleSharedSmart}
                        openManual={id => open('Playlist', id)}
                        openSmart={id => open('SmartPlaylist', id)}
                    />
                ) : (
                <>
                {visibleSmart.length > 0 && (
                    <div className="mb-10">
                        <h2 className="text-xl font-bold text-[var(--vora-text-secondary)] mb-4 flex items-center gap-2">
                            <span className="text-[var(--vora-accent-text)]">⚙</span> Smart Playlists
                        </h2>
                        <MediaGrid>
                            {visibleSmart.map(sp => (
                                <SmartPlaylistTile
                                    key={sp.id}
                                    playlist={sp}
                                    onOpen={() => open('SmartPlaylist', sp.id)}
                                />
                            ))}
                        </MediaGrid>
                    </div>
                )}

                {emptyState ? (
                    <EmptyState
                        title="No playlists yet"
                        description={`Tap New to create one — manual or smart. Music, movies, ${readingTypes.length > 0 ? `shows, ${readingTypes.map(type => type.toLowerCase()).join(', ')}` : 'or shows'}.`}
                        action={(
                            <Button variant="primary" type="button" onClick={() => setChooserOpen(true)}>Create a playlist</Button>
                        )}
                        icon={(
                            <svg width="40" height="40" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.5">
                                <line x1="4" y1="6" x2="20" y2="6" />
                                <line x1="4" y1="12" x2="20" y2="12" />
                                <line x1="4" y1="18" x2="14" y2="18" />
                                <polygon points="17 16 22 19 17 22 17 16" fill="currentColor" />
                            </svg>
                        )}
                    />
                ) : visiblePlaylists.length === 0 ? null : (
                    <>
                        {visibleSmart.length > 0 && <h2 className="text-xl font-bold text-[var(--vora-text-secondary)] mb-4">Your Playlists</h2>}
                        <MediaGrid>
                            {visiblePlaylists.map(p => (
                                <MediaCard
                                    key={p.id}
                                    item={{ type: 'Playlist', title: p.name, itemCount: p.itemCount, mediaTypeLabel: p.mediaType !== 'Mixed' ? p.mediaType : null, sharedByYou: p.isShared }}
                                    shape="square"
                                    {...playlistTileArt(p)}
                                    onClick={() => open('Playlist', p.id)}
                                    onDelete={(e) => handleDelete(e, p.id, p.name)}
                                    fill
                                />
                            ))}
                        </MediaGrid>
                    </>
                )}
                </>
                )}
            </div>

            {chooserOpen && (
                <PlaylistTypeChooser
                    presetType={lockedType === 'music' ? 'Music' : undefined}
                    readingTypes={readingTypes}
                    onCancel={() => setChooserOpen(false)}
                    onPickManual={(t) => { setChooserOpen(false); setManualCreatorType(t); setNewName(''); setNewDescription(''); }}
                    onPickSmart={(t) => { setChooserOpen(false); setSmartEditorType(t); }}
                />
            )}

            {manualCreatorType && (
                <Modal isOpen onClose={() => setManualCreatorType(null)} label="Create Playlist" size="md" cardClassName="p-6">
                        <h2 className="text-2xl font-bold text-[var(--vora-text-primary)] mb-2">Create Playlist</h2>
                        <div className="text-xs uppercase tracking-widest text-[var(--vora-accent-500)] font-bold mb-6">{manualCreatorType}</div>
                        <form onSubmit={handleManualCreate} className="space-y-4">
                            <div>
                                <label className="block text-sm font-bold text-[var(--vora-text-muted)] mb-2">Name</label>
                                <TextField
                                    autoFocus
                                    required
                                    type="text"
                                    value={newName}
                                    onChange={e => setNewName(e.target.value)}
                                    className="w-full"
                                    placeholder={isReadingPlaylist(manualCreatorType) ? READING_CHOICES[manualCreatorType].example : manualCreatorType === 'Music' ? 'e.g. Workout' : manualCreatorType === 'Movies' ? 'e.g. Comfort movies' : manualCreatorType === 'Shows' ? 'e.g. Sunday binge' : 'e.g. My picks'}
                                />
                            </div>
                            <div>
                                <label className="block text-sm font-bold text-[var(--vora-text-muted)] mb-2">Description (Optional)</label>
                                <TextArea
                                    value={newDescription}
                                    onChange={e => setNewDescription(e.target.value)}
                                    className="w-full min-h-[100px] resize-none"
                                />
                            </div>
                            <div className="flex justify-end gap-3 mt-8 pt-4 border-t border-[var(--vora-border-subtle)]">
                                <Button variant="ghost" size="sm" type="button" onClick={() => setManualCreatorType(null)} disabled={isSubmitting}>Cancel</Button>
                                <Button variant="primary" size="sm" type="submit" disabled={isSubmitting}>
                                    {isSubmitting ? 'Creating...' : 'Create'}
                                </Button>
                            </div>
                        </form>
                </Modal>
            )}

            {smartEditorType && (
                <SmartPlaylistEditorModal
                    serverId={serverId}
                    initialMediaType={smartEditorType}
                    onClose={() => setSmartEditorType(null)}
                    onSaved={(summary) => {
                        setSmartEditorType(null);
                        loadSmart();
                        open('SmartPlaylist', summary.id);
                    }}
                />
            )}
        </div>
    );
}

// One smart playlist tile, for your own and for other people's shared ones. Its
// markup used to be written inline in the page; the Shared tab would have been
// the second copy.
function SmartRulesIcon() {
    return (
        <svg viewBox="0 0 24 24" className="h-full w-full" fill="none" stroke="currentColor" strokeWidth="1.5" strokeLinecap="round" aria-hidden="true">
            <line x1="4" y1="6" x2="20" y2="6" />
            <line x1="4" y1="12" x2="20" y2="12" />
            <line x1="4" y1="18" x2="20" y2="18" />
            <circle cx="9" cy="6" r="2" fill="currentColor" />
            <circle cx="15" cy="12" r="2" fill="currentColor" />
            <circle cx="7" cy="18" r="2" fill="currentColor" />
        </svg>
    );
}

function SmartPlaylistTile({ playlist: sp, onOpen }: { playlist: SmartPlaylistSummaryVM; onOpen: () => void }) {
    return (
        <MediaCard
            item={{ type: 'Playlist', title: sp.name, itemCount: sp.trackCount, mediaTypeLabel: sp.mediaType, sharedByYou: sp.isOwner && sp.isShared, ownerName: sp.isOwner ? undefined : sp.ownerName }}
            shape="square"
            imageUrl={sp.artworkUrl}
            placeholderIcon={<SmartRulesIcon />}
            onClick={onOpen}
            fill
        />
    );
}

interface SharedPlaylistsProps {
    manual: PlaylistSummaryVM[];
    smart: SmartPlaylistSummaryVM[];
    openManual: (id: string) => void;
    openSmart: (id: string) => void;
}

// Everything other profiles on this server have shared. Read-only from here:
// no delete control, because none of these are yours to delete. Opening one
// offers Play and Save a copy.
function SharedPlaylists({ manual, smart, openManual, openSmart }: SharedPlaylistsProps) {
    if (manual.length === 0 && smart.length === 0) {
        return (
            <EmptyState
                title="Nothing shared yet"
                description="When someone on this server shares a playlist, it shows up here. To share one of yours, open it and turn on Share."
                icon={(
                    <svg width="40" height="40" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.5" aria-hidden="true">
                        <circle cx="18" cy="5" r="3" />
                        <circle cx="6" cy="12" r="3" />
                        <circle cx="18" cy="19" r="3" />
                        <line x1="8.59" y1="13.51" x2="15.42" y2="17.49" />
                        <line x1="15.41" y1="6.51" x2="8.59" y2="10.49" />
                    </svg>
                )}
            />
        );
    }

    return (
        <>
            {smart.length > 0 && (
                <div className="mb-10">
                    <h2 className="text-xl font-bold text-[var(--vora-text-secondary)] mb-4">Smart Playlists</h2>
                    <MediaGrid>
                        {smart.map(sp => <SmartPlaylistTile key={sp.id} playlist={sp} onOpen={() => openSmart(sp.id)} />)}
                    </MediaGrid>
                </div>
            )}

            {manual.length > 0 && (
                <>
                    {smart.length > 0 && <h2 className="text-xl font-bold text-[var(--vora-text-secondary)] mb-4">Playlists</h2>}
                    <MediaGrid>
                        {manual.map(p => (
                            <MediaCard
                                key={p.id}
                                item={{ type: 'Playlist', title: p.name, itemCount: p.itemCount, mediaTypeLabel: p.mediaType !== 'Mixed' ? p.mediaType : null, ownerName: p.ownerName }}
                                shape="square"
                                {...playlistTileArt(p)}
                                onClick={() => openManual(p.id)}
                                fill
                            />
                        ))}
                    </MediaGrid>
                </>
            )}
        </>
    );
}

interface ChooserProps {
    // Set when the page is embedded somewhere that already fixes the kind — the
    // Music tab, where asking "what kind of playlist?" and offering Movies is a
    // question the user has already answered by being there.
    presetType?: PlaylistMediaType;
    readingTypes: ReadingPlaylistType[];
    onCancel: () => void;
    onPickManual: (type: PlaylistMediaType) => void;
    onPickSmart: (type: PlaylistMediaType) => void;
}

function PlaylistTypeChooser({ presetType, readingTypes, onCancel, onPickManual, onPickSmart }: ChooserProps) {
    const [pickedType, setPickedType] = useState<PlaylistMediaType | null>(presetType ?? null);

    if (!pickedType) {
        return (
            <Modal isOpen onClose={onCancel} label="What kind of playlist?" size="lg" cardClassName="p-6">
                    <div className="flex items-center justify-between mb-6">
                        <h2 className="text-xl font-bold text-[var(--vora-text-primary)]">What kind of playlist?</h2>
                        <CloseButton onClick={onCancel} />
                    </div>
                    <div className="grid grid-cols-2 gap-3">
                        <TypeChoice label="Music" icon="🎵" colorClass="bg-[linear-gradient(135deg,color-mix(in_srgb,var(--vora-accent-500)_70%,var(--vora-bg-canvas)),var(--vora-bg-sunken))]" onClick={() => setPickedType('Music')} />
                        <TypeChoice label="Movies" icon="🎬" colorClass="bg-[linear-gradient(135deg,color-mix(in_srgb,var(--vora-info-500)_70%,var(--vora-bg-canvas)),var(--vora-bg-sunken))]" onClick={() => setPickedType('Movies')} />
                        <TypeChoice label="Shows" icon="📺" colorClass="bg-[linear-gradient(135deg,color-mix(in_srgb,var(--vora-warning-500)_65%,var(--vora-bg-canvas)),color-mix(in_srgb,var(--vora-danger-500)_35%,var(--vora-bg-sunken)))]" onClick={() => setPickedType('Shows')} />
                        <TypeChoice label="Mixed" icon="🎨" colorClass="bg-[linear-gradient(135deg,var(--vora-bg-raised),var(--vora-bg-sunken))]" onClick={() => setPickedType('Mixed')} />
                        {readingTypes.map(type => (
                            <TypeChoice key={type} label={type} icon={READING_CHOICES[type].icon} colorClass="bg-[linear-gradient(135deg,color-mix(in_srgb,var(--vora-success-500)_55%,var(--vora-bg-canvas)),var(--vora-bg-sunken))]" onClick={() => setPickedType(type)} />
                        ))}
                    </div>
            </Modal>
        );
    }

    return (
        <Modal isOpen onClose={onCancel} label="Manual or Smart?" size="lg" cardClassName="p-6">
                <div className="flex items-center justify-between mb-2">
                    <h2 className="text-xl font-bold text-[var(--vora-text-primary)]">Manual or Smart?</h2>
                    <CloseButton onClick={onCancel} />
                </div>
                <div className="text-xs uppercase tracking-widest text-[var(--vora-accent-500)] font-bold mb-6">{pickedType}</div>
                <div className="grid grid-cols-1 sm:grid-cols-2 gap-3">
                    <button
                        onClick={() => onPickManual(pickedType)}
                        className="text-left p-4 border border-[var(--vora-border-subtle)] hover:border-[var(--vora-accent-500)] rounded transition-colors cursor-pointer bg-[var(--vora-bg-canvas)]/40"
                    >
                        <div className="text-lg font-bold text-[var(--vora-text-primary)] mb-1">Manual</div>
                        <div className="text-xs text-[var(--vora-text-muted)]">Pick items yourself. Order them however you like. Best for one-off mixes.</div>
                    </button>
                    {pickedType !== 'Mixed' ? (
                        <button
                            onClick={() => onPickSmart(pickedType)}
                            className="text-left p-4 border border-[var(--vora-border-subtle)] hover:border-[var(--vora-accent-500)] rounded transition-colors cursor-pointer bg-[var(--vora-bg-canvas)]/40"
                        >
                            <div className="text-lg font-bold text-[var(--vora-text-primary)] mb-1 flex items-center gap-2"><span className="text-[var(--vora-accent-text)]">⚙</span> Smart</div>
                            <div className="text-xs text-[var(--vora-text-muted)]">Define rules. Auto-updates as your library changes. Best for living views like "Unwatched comedy" or "Heavy rotation rock."</div>
                        </button>
                    ) : (
                        <div className="p-4 border border-dashed border-[var(--vora-border-subtle)] rounded bg-[var(--vora-bg-canvas)]/20 opacity-60">
                            <div className="text-lg font-bold text-[var(--vora-text-muted)] mb-1">Smart</div>
                            <div className="text-xs text-[var(--vora-text-muted)]">Smart playlists need a single media type. Pick any type but Mixed.</div>
                        </div>
                    )}
                </div>
                <div className="flex justify-end mt-6 pt-4 border-t border-[var(--vora-border-subtle)]">
                    <Button variant="ghost" size="sm" onClick={() => setPickedType(null)}>Back</Button>
                </div>
        </Modal>
    );
}

function TypeChoice({ label, icon, colorClass, onClick }: { label: string; icon: string; colorClass: string; onClick: () => void }) {
    return (
        <button
            onClick={onClick}
            className={`p-6 rounded border border-[var(--vora-border-subtle)] hover:border-[var(--vora-accent-500)] transition-all cursor-pointer text-left ${colorClass}`}
        >
            <div className="text-3xl mb-2">{icon}</div>
            <div className="font-bold text-[var(--vora-text-primary)] text-lg">{label}</div>
        </button>
    );
}
