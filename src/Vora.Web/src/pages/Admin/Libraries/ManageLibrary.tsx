import { useState, useEffect, useRef, useCallback } from 'react';
import { useParams, useNavigate } from 'react-router-dom';
import { libraryService, type MediaLibrary } from '../../../api/Media/libraryService';
import { libraryAdminService, type MarkerCoverageVM, type ThumbnailCoverageVM } from '../../../api/Media/libraryAdminService';
import { pluginAdminService, type PluginOptionVM } from '../../../api/System/pluginAdminService';
import PageHeader from '../../../components/Admin/Primitives/PageHeader';
import FolderPathInput from '../../../components/Admin/FolderBrowser/FolderPathInput';
import { useDialog } from '../../../dialogs';
import { libraryHasVideoContent, libraryHoldsBooks } from '../../../utils/libraryTypes';
import MinimumCollectionSizeField from '../../../components/Admin/Libraries/MinimumCollectionSizeField';
import DefaultAgeRatingField from '../../../components/Admin/Libraries/DefaultAgeRatingField';
import LocalFilesFields from '../../../components/Admin/Libraries/LocalFilesFields';
import ReadAlongFields from '../../../components/Admin/Libraries/ReadAlongFields';
import RemoveReadAlongFiles from '../../../components/Admin/Libraries/RemoveReadAlongFiles';
import ComicTextCard from '../../../components/Admin/Libraries/ComicTextCard';
import CoverageStat from '../../../components/Admin/Libraries/CoverageStat';
import SkipMarkerFields from '../../../components/Admin/Libraries/SkipMarkerFields';
import EpisodeFileNamesFields from '../../../components/Admin/Libraries/EpisodeFileNamesFields';
import { errorDetail } from '../../../utils/apiError';
import { useSignalREvent } from '../../../hooks/useSignalREvent';
import FieldLabel from '../../../components/Admin/Primitives/FieldLabel';
import WithInfo from '../../../components/Admin/Primitives/WithInfo';
import { bookLibraryTexts, LIBRARY_INFO } from '../../../components/Admin/Libraries/libraryFieldInfo';
import BookFileNamesFields, { type BookLibraryType } from '../../../components/Admin/Libraries/BookFileNamesFields';
import ExcludeFiltersFields from '../../../components/Admin/Libraries/ExcludeFiltersFields';
import SharedFoldersNotice, { type LeftOutElsewhere } from '../../../components/Admin/Libraries/SharedFoldersNotice';
import Button from '../../../components/Client/Primitives/Button';
import { SelectField, TextArea, TextField } from '../../../components/Client/Primitives/Field';
import Checkbox from '../../../components/Admin/Primitives/Checkbox';
import CheckboxRow from '../../../components/Admin/Primitives/CheckboxRow';
import { CARD_COLUMNS } from '../../../components/Admin/Primitives/wideLayout';

const BOOK_TYPES: readonly BookLibraryType[] = ['EBook', 'Audiobook', 'Comic'];

function SectionHeading({ info, infoLabel = '', children }: { info?: string, infoLabel?: string, children: React.ReactNode }) {
    return (
        <div className="pb-2 border-b border-[var(--vora-border-subtle)]">
            <WithInfo label={infoLabel} info={info}>
                <h2 className="text-base font-semibold text-[var(--vora-text-primary)]">{children}</h2>
            </WithInfo>
        </div>
    );
}

function MarkerCoverageCard({ libraryId, libraryType, serverId }: { libraryId: string, libraryType: string, serverId?: string }) {
    const [coverage, setCoverage] = useState<MarkerCoverageVM | null>(null);
    const [loading, setLoading] = useState(false);
    const dialog = useDialog();

    const analyze = async (force: boolean) => {
        if (force) {
            const ok = await dialog.confirm({
                title: 'Re-analyze everything?',
                message: 'This re-runs marker detection on every item in this library, including ones already analyzed, and asks marker providers again when the library takes its markers online. It replaces the markers this server found and can take a long time. Markers edited by hand and locked items are kept. If the server restarts, it carries on where it stopped. Continue?',
                confirmText: 'Re-analyze all',
            });
            if (!ok) return;
        }
        try {
            await libraryAdminService.analyzeLibrary(libraryId, force, serverId);
            void dialog.alert({
                title: force ? 'Re-analysis started' : 'Analysis started',
                message: force
                    ? 'Marker detection queued for every item in this library.'
                    : 'Marker detection queued for items not yet analyzed. Use the coverage below to track progress.',
            });
        } catch (err) {
            console.error(err);
            void dialog.alert({ title: 'Error', message: `Failed to trigger library ${force ? 're-analysis' : 'analysis'}.` });
        }
    };

    // Markers are intros, recaps and credits — a music library has none of
    // those, so the card was asking for coverage it could only ever report as
    // "no movies or episodes yet". The thumbnail card next door already skipped
    // non-video libraries; this one did not.
    const isVideoType = libraryHasVideoContent(libraryType);

    const load = async () => {
        if (!isVideoType) return;
        setLoading(true);
        try {
            const data = await libraryAdminService.getLibraryMarkerCoverage(libraryId, serverId);
            setCoverage(data);
        } catch (err) {
            console.error('Failed to load marker coverage', err);
        } finally {
            setLoading(false);
        }
    };

    const loadRef = useRef(load);
    useEffect(() => {
        loadRef.current = load;
    });

    useEffect(() => {
        void loadRef.current();
    }, [libraryId, serverId, isVideoType]);

    useSignalREvent<string>('LibraryUpdated', useCallback((updatedId: string) => {
        if (updatedId === libraryId) void loadRef.current();
    }, [libraryId]));

    const removeMarkers = async () => {
        const ok = await dialog.confirm({
            title: 'Delete markers?',
            message: 'This deletes every intro, recap, preview and credits marker in this library, so players stop offering Skip Intro and Skip Credits here. Markers you edited by hand (locked) are kept. Analyze library finds them again while detection is turned on.',
            confirmText: 'Delete markers',
        });
        if (!ok) return;
        try {
            await libraryAdminService.removeLibraryMarkers(libraryId, serverId);
            void dialog.alert({ title: 'Deleting markers', message: 'The markers are being deleted in the background. The counts update when it finishes.' });
        } catch (err) {
            console.error(err);
            void dialog.alert({ title: 'Error', message: 'Failed to start deleting the markers.' });
        }
    };

    if (!isVideoType) return null;
    if (!coverage && !loading) return null;

    const pct = (n: number) => coverage && coverage.totalItems > 0
        ? Math.round((n / coverage.totalItems) * 100)
        : 0;

    return (
        <div className="vora-card p-5 space-y-4">
            <div className="flex items-center justify-between gap-2 max-md:flex-col max-md:items-start max-md:gap-3">
                <h2 className="text-base font-semibold" style={{ color: 'var(--vora-text-primary)' }}>Marker coverage</h2>
                <div className="flex items-center gap-2 max-md:flex-wrap">
                    <Button
                        type="button"
                        onClick={load}
                        disabled={loading}
                        size="xs"
                    >
                        {loading ? 'Refreshing…' : 'Refresh'}
                    </Button>
                    <Button type="button" onClick={() => analyze(false)} size="xs">Analyze library</Button>
                    <Button type="button" onClick={() => analyze(true)} size="xs">Re-analyze all</Button>
                    <Button type="button" onClick={removeMarkers} disabled={!coverage || coverage.itemsWithAnyMarker === 0} variant="danger-soft" size="xs">Delete markers</Button>
                </div>
            </div>
            {coverage && coverage.totalItems === 0 ? (
                <p className="text-sm" style={{ color: 'var(--vora-text-muted)' }}>This library has no movies or episodes yet.</p>
            ) : coverage ? (
                <div className="grid grid-cols-2 gap-3 sm:grid-cols-4">
                    <CoverageStat label="Total items" value={`${coverage.totalItems}`} />
                    <CoverageStat label="With any marker" value={`${coverage.itemsWithAnyMarker} (${pct(coverage.itemsWithAnyMarker)}%)`} />
                    <CoverageStat label="Intro" value={`${coverage.itemsWithIntro} (${pct(coverage.itemsWithIntro)}%)`} />
                    <CoverageStat label="Credits" value={`${coverage.itemsWithCredits} (${pct(coverage.itemsWithCredits)}%)`} />
                    <CoverageStat label="Credits scene" value={`${coverage.itemsWithCreditsScene}`} />
                    <CoverageStat label="Recap" value={`${coverage.itemsWithRecap}`} />
                    <CoverageStat label="Preview" value={`${coverage.itemsWithPreview}`} />
                    <CoverageStat label="Missing duration" value={`${coverage.itemsMissingDuration}`} warn={coverage.itemsMissingDuration > 0} />
                </div>
            ) : (
                <div className="vora-skeleton h-24" />
            )}
            <p className="text-xs" style={{ color: 'var(--vora-text-muted)' }}>
                Counts are over movies + episodes only. Items with locked markers are skipped by automatic re-analysis and keep whatever markers were last saved. Turning detection off keeps the markers already found; "Delete markers" removes them (locked ones stay).
            </p>
        </div>
    );
}

function ThumbnailCoverageCard({ libraryId, libraryType, enabled, serverId }: { libraryId: string, libraryType: string, enabled: boolean, serverId?: string }) {
    const [coverage, setCoverage] = useState<ThumbnailCoverageVM | null>(null);
    const [loading, setLoading] = useState(false);
    const [regenerating, setRegenerating] = useState(false);
    const dialog = useDialog();

    const isVideoType = libraryHasVideoContent(libraryType);

    const load = async () => {
        if (!isVideoType) return;
        setLoading(true);
        try {
            const data = await libraryAdminService.getLibraryThumbnailCoverage(libraryId, serverId);
            setCoverage(data);
        } catch (err) {
            console.error('Failed to load thumbnail coverage', err);
        } finally {
            setLoading(false);
        }
    };

    const loadRef = useRef(load);
    useEffect(() => {
        loadRef.current = load;
    });

    useEffect(() => {
        void loadRef.current();
    }, [libraryId, serverId, isVideoType]);

    useSignalREvent<string>('LibraryUpdated', useCallback((updatedId: string) => {
        if (updatedId === libraryId) void loadRef.current();
    }, [libraryId]));

    const removeThumbnails = async () => {
        const ok = await dialog.confirm({
            title: 'Delete thumbnails?',
            message: enabled
                ? 'This deletes every preview thumbnail in this library, so the scrub bar shows no previews here. Thumbnails are still turned on for this library, so the next daily pass makes them again; turn the setting off first to keep them gone.'
                : 'This deletes every preview thumbnail in this library, so the scrub bar shows no previews here.',
            confirmText: 'Delete thumbnails',
        });
        if (!ok) return;
        try {
            await libraryAdminService.removeLibraryThumbnails(libraryId, serverId);
            void dialog.alert({ title: 'Deleting thumbnails', message: 'The thumbnails are being deleted in the background. The counts update when it finishes.' });
        } catch (err) {
            console.error(err);
            void dialog.alert({ title: 'Error', message: 'Failed to start deleting the thumbnails.' });
        }
    };

    const regenerate = async (force: boolean) => {
        if (force) {
            const ok = await dialog.confirm('Regenerate ALL thumbnails for this library? This redoes every item, including ones that already have thumbnails.');
            if (!ok) return;
        }
        setRegenerating(true);
        try {
            await libraryAdminService.regenerateLibraryThumbnails(libraryId, force, serverId);
            await dialog.alert('Video thumbnail generation started in the background!');
            void load();
        } catch (err) {
            console.error('Failed to queue thumbnail regeneration', err);
            await dialog.alert('Failed to queue thumbnail regeneration.');
        } finally {
            setRegenerating(false);
        }
    };

    if (!isVideoType) return null;
    if (!coverage && !loading) return null;

    const pct = coverage && coverage.total > 0 ? Math.round((coverage.withThumbnails / coverage.total) * 100) : 0;

    return (
        <div className="vora-card p-5 space-y-4">
            <div className="flex items-center justify-between max-md:flex-col max-md:items-start max-md:gap-3">
                <h2 className="text-base font-semibold" style={{ color: 'var(--vora-text-primary)' }}>Video preview thumbnails</h2>
                <div className="flex items-center gap-2 max-md:flex-wrap">
                    <Button type="button" onClick={load} disabled={loading} size="xs">
                        {loading ? 'Refreshing…' : 'Refresh'}
                    </Button>
                    <Button type="button" onClick={() => regenerate(false)} disabled={regenerating || !enabled} size="xs" title={enabled ? '' : 'Enable the checkbox in library settings first'}>
                        {regenerating ? 'Queued…' : 'Regenerate missing'}
                    </Button>
                    <Button type="button" onClick={() => regenerate(true)} disabled={regenerating || !enabled} size="xs" title={enabled ? 'Redo every item, including ones that already have thumbnails' : 'Enable the checkbox in library settings first'}>
                        {regenerating ? 'Queued…' : 'Regenerate all'}
                    </Button>
                    <Button type="button" onClick={removeThumbnails} disabled={!coverage || coverage.withThumbnails === 0} variant="danger-soft" size="xs">Delete thumbnails</Button>
                </div>
            </div>
            {!enabled && (
                <p className="text-xs" style={{ color: 'var(--vora-warning-text)' }}>
                    Thumbnails are disabled for this library. Turn on "Enable video preview thumbnails" above to start generation on the next scheduled pass.
                </p>
            )}
            {coverage && coverage.total === 0 ? (
                <p className="text-sm" style={{ color: 'var(--vora-text-muted)' }}>This library has no movies or episodes yet.</p>
            ) : coverage ? (
                <div className="grid grid-cols-2 gap-3 sm:grid-cols-3">
                    <CoverageStat label="Total items" value={`${coverage.total}`} />
                    <CoverageStat label="With thumbnails" value={`${coverage.withThumbnails} (${pct}%)`} />
                    <CoverageStat label="Missing" value={`${coverage.total - coverage.withThumbnails}`} warn={coverage.total - coverage.withThumbnails > 0} />
                </div>
            ) : (
                <div className="vora-skeleton h-20" />
            )}
            <p className="text-xs" style={{ color: 'var(--vora-text-muted)' }}>
                Generation runs daily at the time set under Scanning & Analysis → Previews & Subtitles. Items with locked thumbnails are skipped. "Regenerate missing" fills the gaps; "Regenerate all" redoes every item. Both carry on where they stopped if the server restarts. Turning thumbnails off for this library deletes them; "Delete thumbnails" does the same without changing the setting.
            </p>
        </div>
    );
}

export default function ManageLibrary() {
    const { serverId, id } = useParams<{ serverId?: string, id: string }>();
    const navigate = useNavigate();
    const dialog = useDialog();

    const [library, setLibrary] = useState<MediaLibrary | null>(null);
    const [saving, setSaving] = useState(false);
    const [newPath, setNewPath] = useState('');
    const [leftOutElsewhere, setLeftOutElsewhere] = useState<LeftOutElsewhere[]>([]);
    const [providers, setProviders] = useState<PluginOptionVM[]>([]);
    const [ratingProviders, setRatingProviders] = useState<PluginOptionVM[]>([]);
    const [artworkProviders, setArtworkProviders] = useState<PluginOptionVM[]>([]);


    useEffect(() => {
        if (id) {
            // The library is fetched first because its type decides which plugins
            // apply, and that decision is the server's to make — asking for the
            // full list and filtering it here is what let the rule exist in three
            // places at once.
            libraryService.getLibraryById(id, serverId).then(async lib => {
                const [meta, ratings, artwork] = await Promise.all([
                    pluginAdminService.getMetadataProviders(serverId, lib.type),
                    pluginAdminService.getRatingsProviders(serverId, lib.type),
                    pluginAdminService.getArtworkProviders(serverId, lib.type),
                ]);
                return [lib, meta, ratings, artwork] as const;
            }).then(([lib, meta, ratings, artwork]) => {
                setLibrary(lib);
                setProviders(meta);
                setRatingProviders(ratings);
                setArtworkProviders(artwork);
            }).catch(console.error);
        }
    }, [id, serverId]);

    if (!library) {
        return (
            <div data-vora-page="">
                <PageHeader title="Manage Library" />
                <div className="p-8 max-md:p-4"><div className="vora-skeleton h-64" /></div>
            </div>
        );
    }

    const showAlert = (title: string, message: string) => { void dialog.alert({ title, message }); };
    const showConfirm = (title: string, message: string, onConfirm: () => void) => {
        void dialog.confirm({ title, message, tone: 'danger', confirmText: 'Confirm delete' }).then((ok) => { if (ok) onConfirm(); });
    };

    const handleChange = <K extends keyof MediaLibrary>(field: K, value: MediaLibrary[K]) => {
        setLibrary({ ...library, [field]: value });
    };

    const addPath = (path: string): boolean => {
        const trimmed = path.trim();
        if (!trimmed) return false;
        if (library.folderPaths.includes(trimmed)) {
            showAlert('Duplicate path', 'This path is already in the library.');
            return false;
        }
        handleChange('folderPaths', [...library.folderPaths, trimmed]);
        return true;
    };

    const handleAddPath = () => {
        if (addPath(newPath)) setNewPath('');
    };

    const handleRemovePath = (pathToRemove: string) => {
        handleChange('folderPaths', library.folderPaths.filter(p => p !== pathToRemove));
    };

    const handleSave = async () => {
        setSaving(true);
        try {
            await libraryAdminService.updateLibrary(library.id, library, serverId);
            for (const { libraryId, folderPath } of leftOutElsewhere) await libraryAdminService.leaveOutFolder(libraryId, folderPath, serverId);
            setLeftOutElsewhere([]);
            showAlert('Success', 'Settings saved.');
        } catch (err) {
            showAlert('Error', errorDetail(err, 'Failed to save settings'));
            console.error(err);
        } finally {
            setSaving(false);
        }
    };

    const handleDelete = () => {
        showConfirm(
            'Delete library',
            'Are you absolutely sure you want to delete this library?\n\nThis will remove all associated media records from Vora (your physical files on disk will NOT be touched).\n\nDeletion runs in the background — for a large library it may take a little while to fully disappear. You can watch its progress under Tasks & Logs.',
            async () => {
                try {
                    await libraryAdminService.deleteLibrary(library.id, serverId);
                    navigate(serverId ? `/admin/server/${serverId}/libraries` : '/admin/libraries');
                } catch (err) {
                    showAlert('Error', 'Failed to start library deletion. Please check the console.');
                    console.error(err);
                }
            },
        );
    };

    const handleToggleWatch = async () => {
        const newState = !library.isBeingWatched;
        try {
            await libraryAdminService.toggleWatch(library.id, newState, serverId);
            setLibrary({ ...library, isBeingWatched: newState, enableRealTimeWatching: newState });
        } catch (err) {
            showAlert('Error', 'Failed to toggle folder watching.');
            console.error(err);
        }
    };

    // Already narrowed to this library's type by the server.
    const availableMetadataProviders = providers;
    const availableRatingProviders = ratingProviders;
    const availableArtworkProviders = artworkProviders;
    const isTvShow = library.type.toLowerCase() === 'tvshow';
    const isMusic = library.type.toLowerCase() === 'music';
    const isEbook = library.type.toLowerCase() === 'ebook';
    const isBooks = libraryHoldsBooks(library.type);
    const isComic = library.type.toLowerCase() === 'comic';
    const bookTexts = bookLibraryTexts(library.type);
    const bookType = BOOK_TYPES.find(type => type === library.type);
    const showVideoOptions = library.type.toLowerCase() === 'movie' || library.type.toLowerCase() === 'tvshow';
    const showVideoPreviewThumbnails = library.type.toLowerCase() === 'movie' || library.type.toLowerCase() === 'tvshow' || library.type.toLowerCase() === 'homevideo';
    const backUrl = serverId ? `/admin/server/${serverId}/libraries` : '/admin/libraries';

    return (
        <div data-vora-page="">
            <PageHeader
                title={`Manage: ${library.name}`}
                breadcrumb={
                    <Button type="button" onClick={() => navigate(backUrl)} variant="link">
                        ← Back to libraries
                    </Button>
                }
                actions={
                    <Button type="button" onClick={handleSave} disabled={saving} variant="primary">
                        {saving ? 'Saving…' : 'Save changes'}
                    </Button>
                }
            />

            <div className="px-8 max-md:px-4 pb-10 pt-6 space-y-6">
                <div className="vora-card p-5 flex flex-wrap gap-2">
                    <Button
                        type="button"
                        onClick={handleToggleWatch}
                        variant={library.isBeingWatched?'danger-soft':'secondary'} size="xs"
                    >
                        {library.isBeingWatched ? 'Stop watching' : 'Start watching'}
                    </Button>
                    <div className="ml-auto flex flex-wrap gap-2">
                        <Button
                            type="button"
                            onClick={async () => {
                                try {
                                    await libraryAdminService.triggerScan(library.id, serverId);
                                    showAlert('Scan started', 'Scan triggered. Check the server console.');
                                } catch (err) {
                                    console.error(err);
                                    showAlert('Error', 'Failed to trigger scan.');
                                }
                            }}
                            size="xs"
                        >
                            Run scan
                        </Button>
                        {!isBooks && (
                            <>
                                <Button
                                    type="button"
                                    onClick={async () => {
                                        try {
                                            await libraryAdminService.refreshRatings(library.id, true, serverId);
                                            showAlert('Refresh started', isMusic
                                                ? 'Fetching listeners, plays, tags and biographies (ListenBrainz and MusicBrainz) for every artist in this library.'
                                                : 'Ratings refresh triggered.');
                                        } catch (err) {
                                            console.error(err);
                                            showAlert('Error', isMusic ? 'Failed to start the popularity refresh.' : 'Failed to trigger ratings refresh.');
                                        }
                                    }}
                                    title={isMusic
                                        ? 'Fetch listeners, plays, tags and biographies from ListenBrainz and MusicBrainz for every artist now, without waiting for the monthly refresh'
                                        : `Re-fetch ratings for every ${isTvShow ? 'show, then for episodes' : 'item'}; if a provider runs out of daily requests, the rest waits for a later pass`}
                                    size="xs"
                                >
                                    {isMusic ? 'Refresh popularity' : 'Refresh ratings'}
                                </Button>
                                <Button
                                    type="button"
                                    onClick={async () => {
                                        try {
                                            await libraryAdminService.refreshMetadata(library.id, false, serverId);
                                            showAlert('Refresh started', isMusic
                                                ? 'Fetching artwork for artists and albums that are missing it.'
                                                : 'Fetching details, artwork and ratings for items that are missing them.');
                                        } catch (err) {
                                            console.error(err);
                                            showAlert('Error', 'Failed to trigger metadata refresh.');
                                        }
                                    }}
                                    title="Fill in details and artwork that are missing; items that already have them are left alone"
                                    size="xs"
                                >
                                    Refresh metadata
                                </Button>
                                <Button
                                    type="button"
                                    onClick={async () => {
                                        const ok = await dialog.confirm({
                                            title: 'Replace all metadata?',
                                            message: isMusic
                                                ? 'This re-fetches artwork for every artist and album in this library, replacing anything that is not locked.'
                                                : isTvShow
                                                    ? 'This re-fetches details and artwork for every show, season and episode in this library, and ratings for the shows and seasons, replacing what is there, even fields you locked. Episodes are rated by Refresh ratings. On a large library it can take hours.'
                                                    : 'This re-fetches details, artwork and ratings for every item in this library, replacing what is there, even fields you locked. On a large library it can take hours.',
                                            confirmText: 'Replace all',
                                        });
                                        if (!ok) return;
                                        try {
                                            await libraryAdminService.refreshMetadata(library.id, true, serverId);
                                            showAlert('Refresh started', 'Re-fetching metadata for everything in this library.');
                                        } catch (err) {
                                            console.error(err);
                                            showAlert('Error', 'Failed to trigger metadata refresh.');
                                        }
                                    }}
                                    size="xs"
                                >
                                    Replace all metadata
                                </Button>
                            </>
                        )}
                    </div>
                </div>

                <div className={CARD_COLUMNS}>
                    <MarkerCoverageCard libraryId={library.id} libraryType={library.type} serverId={serverId} />

                    <ThumbnailCoverageCard libraryId={library.id} libraryType={library.type} enabled={library.enableVideoPreviewThumbnails} serverId={serverId} />

                    {isComic && <ComicTextCard libraryId={library.id} serverId={serverId} />}

                    <div className="vora-card p-6 space-y-6">
                        <SectionHeading>General</SectionHeading>

                        <div>
                            <FieldLabel info={LIBRARY_INFO.name}>Library Name</FieldLabel>
                            <TextField
                                type="text"
                                value={library.name}
                                onChange={e => handleChange('name', e.target.value)}
                            />
                        </div>

                        {!isBooks && (
                            <div>
                                <FieldLabel info={LIBRARY_INFO.metadataProvider}>Metadata Provider</FieldLabel>
                                <SelectField
                                    value={library.metadataProviderId || 'tmdb_metadata'}
                                    onChange={e => handleChange('metadataProviderId', e.target.value)}
                                >
                                    {availableMetadataProviders.map(p => <option key={p.id} value={p.id}>{p.name}</option>)}
                                </SelectField>
                            </div>
                        )}

                        {showVideoOptions && (
                            <div className="grid grid-cols-1 md:grid-cols-2 gap-6">
                                <div>
                                    <FieldLabel info={LIBRARY_INFO.rating1}>Third Party Rating 1</FieldLabel>
                                    <SelectField
                                        value={library.thirdPartyRating1ProviderId || ''}
                                        onChange={e => handleChange('thirdPartyRating1ProviderId', e.target.value)}
                                    >
                                        <option value="">None</option>
                                        {availableRatingProviders.map(p => <option key={p.id} value={p.id}>{p.name}</option>)}
                                    </SelectField>
                                </div>
                                <div>
                                    <FieldLabel info={LIBRARY_INFO.rating2}>Third Party Rating 2</FieldLabel>
                                    <SelectField
                                        value={library.thirdPartyRating2ProviderId || ''}
                                        onChange={e => handleChange('thirdPartyRating2ProviderId', e.target.value)}
                                    >
                                        <option value="">None</option>
                                        {availableRatingProviders.map(p => <option key={p.id} value={p.id}>{p.name}</option>)}
                                    </SelectField>
                                </div>
                            </div>
                        )}

                        {!isBooks && (
                            <div>
                                <FieldLabel info={LIBRARY_INFO.artworkProvider}>Artwork Provider</FieldLabel>
                                <SelectField
                                    value={library.artworkProviderId || ''}
                                    onChange={e => handleChange('artworkProviderId', e.target.value)}
                                >
                                    {availableArtworkProviders.map(p => <option key={p.id} value={p.id}>{p.name}</option>)}
                                </SelectField>
                            </div>
                        )}

                        {isBooks && <DefaultAgeRatingField info={bookTexts?.defaultAgeRating} value={library.defaultAgeRating} onChange={rating => handleChange('defaultAgeRating', rating)} />}

                        {isBooks && !isComic && (
                            <ReadAlongFields
                                isEbookLibrary={isEbook}
                                isOn={library.enableReadAlong ?? true}
                                savesBesideBooks={library.saveReadAlongBesideBooks ?? false}
                                onToggle={isOn => handleChange('enableReadAlong', isOn)}
                                onToggleBesideBooks={saves => handleChange('saveReadAlongBesideBooks', saves)}
                            />
                        )}
                        {isComic && (
                            <CheckboxRow
                                checked={library.readComicTextAhead ?? false}
                                onChange={isOn => handleChange('readComicTextAhead', isOn)}
                                label="Read comics ahead for Read aloud"
                                info={LIBRARY_INFO.comicTextAhead}
                            />
                        )}
                        {isEbook && <RemoveReadAlongFiles libraryId={library.id} serverId={serverId} />}

                        {showVideoOptions && (
                            <LocalFilesFields
                                mode={library.localMetadataMode ?? 0}
                                preferLocalArtwork={library.preferLocalArtwork ?? false}
                                onModeChange={mode => handleChange('localMetadataMode', mode)}
                                onPreferLocalArtworkChange={prefer => handleChange('preferLocalArtwork', prefer)}
                            />
                        )}

                    </div>

                    <div className="vora-card p-6 space-y-6">
                        <SectionHeading info={LIBRARY_INFO.folderPaths} infoLabel="Folder Paths">Folder Paths</SectionHeading>
                        <div className="space-y-3">
                            {library.folderPaths.map((path, idx) => (
                                <div key={idx} className="flex justify-between items-center bg-[var(--vora-bg-sunken)] p-3 rounded-md border border-[var(--vora-border-subtle)]">
                                    <span className="text-[var(--vora-text-secondary)] font-mono text-sm break-all">{path}</span>
                                    <Button
                                        type="button"
                                        onClick={() => handleRemovePath(path)}
                                        variant="danger-soft" size="xs" className="shrink-0"
                                    >
                                        Remove
                                    </Button>
                                </div>
                            ))}
                            {library.folderPaths.length === 0 && (
                                <p className="text-sm text-[var(--vora-text-muted)] italic">No folder paths added yet.</p>
                            )}

                            <div className="flex gap-2 mt-3 flex-wrap">
                                <div className="flex-1 min-w-[260px]">
                                    <FolderPathInput
                                        value={newPath}
                                        onChange={setNewPath}
                                        onBrowseSelect={addPath}
                                        onEnter={handleAddPath}
                                        placeholder={`Pick or paste a folder (e.g. ${bookTexts?.folderExample ?? '/media/movies'})`}
                                        serverId={serverId}
                                        modalTitle="Add library folder"
                                    />
                                </div>
                                <Button type="button" onClick={handleAddPath}>Add path</Button>
                            </div>
                            <SharedFoldersNotice
                                type={library.type}
                                folderPaths={library.folderPaths}
                                excludeFilters={library.excludeFilters}
                                libraryId={library.id}
                                leftOutElsewhere={leftOutElsewhere}
                                onLeaveOutElsewhere={setLeftOutElsewhere}
                                onLeaveOutHere={path => handleChange('excludeFilters', [...(library.excludeFilters ?? []), path])}
                                serverId={serverId}
                            />
                        </div>

                        {library.type === 'TvShow' ? (
                            <>
                                <SectionHeading>Episode file names</SectionHeading>
                                <EpisodeFileNamesFields
                                    folderPaths={library.folderPaths}
                                    excludeFilters={library.excludeFilters ?? []}
                                    scannerRegex={library.scannerRegex}
                                    onScannerRegexChange={pattern => handleChange('scannerRegex', pattern)}
                                    serverId={serverId}
                                />
                            </>
                        ) : bookType ? (
                            <>
                                <SectionHeading>File names</SectionHeading>
                                <BookFileNamesFields
                                    type={bookType}
                                    folderPaths={library.folderPaths}
                                    excludeFilters={library.excludeFilters ?? []}
                                    scannerRegex={library.scannerRegex}
                                    onScannerRegexChange={pattern => handleChange('scannerRegex', pattern)}
                                    serverId={serverId}
                                />
                            </>
                        ) : (
                            <>
                                <SectionHeading>Filename Scanner Regex</SectionHeading>
                                <div className="space-y-2">
                                    <TextArea
                                        value={library.scannerRegex ?? ''}
                                        onChange={e => handleChange('scannerRegex', e.target.value)}
                                        rows={3}
                                        spellCheck={false}
                                        placeholder="Leave blank to restore the default parser for this library type"
                                        className="font-mono text-xs"
                                    />
                                    <p className="text-xs text-[var(--vora-text-muted)]">
                                        How the local scanner parses filenames. Named groups it reads for movies: <span className="font-mono">Title</span>, <span className="font-mono">Year</span>, <span className="font-mono">Provider</span>, <span className="font-mono">ProviderId</span>.
                                        Leave blank to restore the default. Resolution and edition (including Radarr/Sonarr <span className="font-mono">{'{edition-...}'}</span> tags) are detected separately; audio/video codecs come from file analysis.
                                    </p>
                                </div>
                            </>
                        )}

                        <SectionHeading>Exclude Filters</SectionHeading>
                        <ExcludeFiltersFields forBooks={isBooks} filters={library.excludeFilters} onChange={filters => handleChange('excludeFilters', filters)} serverId={serverId} />

                    </div>

                    <div className="vora-card p-6 space-y-6">
                        <SectionHeading>Options</SectionHeading>
                        <div className="bg-[var(--vora-info-soft)] border border-[var(--vora-info-500)]/30 p-3 rounded-md transition-colors hover:bg-[var(--vora-info-soft)]/70">
                            <WithInfo label="Real-Time Folder Watching" info={bookTexts?.watching ?? LIBRARY_INFO.watching}>
                                <label className="flex items-center gap-3 cursor-pointer select-none">
                                    <Checkbox
                                        checked={library.enableRealTimeWatching}
                                        onChange={e => handleChange('enableRealTimeWatching', e.target.checked)}
                                    />
                                    <span className="text-sm font-semibold text-[var(--vora-info-text)]">Enable Real-Time Folder Watching</span>
                                </label>
                            </WithInfo>
                        </div>

                        <div className="grid grid-cols-1 md:grid-cols-2 gap-3">
                            {showVideoOptions && <CheckboxRow checked={library.findExtras} onChange={v => handleChange('findExtras', v)} label="Find extras" info={LIBRARY_INFO.findExtras} />}
                            {showVideoOptions && <CheckboxRow checked={library.onlyShowTrailers} onChange={v => handleChange('onlyShowTrailers', v)} label="Only show trailers" info={LIBRARY_INFO.onlyTrailers} />}
                            {showVideoPreviewThumbnails && <CheckboxRow checked={library.enableVideoPreviewThumbnails} onChange={v => handleChange('enableVideoPreviewThumbnails', v)} label="Enable video preview thumbnails" info={LIBRARY_INFO.previewThumbnails} />}
                            {isEbook && <CheckboxRow checked={library.hideProtectedBooks ?? false} onChange={v => handleChange('hideProtectedBooks', v)} label="Hide protected books" info={LIBRARY_INFO.hideProtectedBooks} />}
                            {isTvShow && <CheckboxRow checked={library.useSeasonTitles} onChange={v => handleChange('useSeasonTitles', v)} label="Use season titles" info={LIBRARY_INFO.useSeasonTitles} />}
                            {showVideoOptions && <CheckboxRow checked={library.enableIntroDetection} onChange={v => handleChange('enableIntroDetection', v)} label={isTvShow ? 'Enable intro detection' : 'Enable intro detection (studio logos and opening titles)'} info={LIBRARY_INFO.introDetection} />}
                            {showVideoOptions && <CheckboxRow checked={library.enableCreditsDetection} onChange={v => handleChange('enableCreditsDetection', v)} label="Enable credits detection" info={LIBRARY_INFO.creditsDetection} />}
                            {isTvShow && <CheckboxRow checked={library.enablePreviewDetection} onChange={v => handleChange('enablePreviewDetection', v)} label="Enable next-episode preview skips" info={LIBRARY_INFO.previewDetection} />}
                        </div>

                        {showVideoOptions && (
                            <SkipMarkerFields
                                source={library.markerSource ?? 'ServerDetection'}
                                serverId={serverId}
                                onSourceChange={source => handleChange('markerSource', source)}
                                findOnPlaybackSwitch={<CheckboxRow checked={library.findMarkersOnPlayback ?? false} onChange={v => handleChange('findMarkersOnPlayback', v)} label="Look up markers when a title that hasn’t been looked up yet starts playing" />}
                            />
                        )}

                        {showVideoOptions && (
                            <div className="grid grid-cols-1 md:grid-cols-2 gap-6">
                                <MinimumCollectionSizeField value={library.minimumCollectionSize ?? 3} onChange={v => handleChange('minimumCollectionSize', v)} />
                            </div>
                        )}

                    </div>

                    {isTvShow && (
                        <div className="vora-card p-6 space-y-6">
                            <SectionHeading>TV Show Settings</SectionHeading>

                            <div className="grid grid-cols-1 md:grid-cols-2 gap-6">
                                <div>
                                    <FieldLabel info={LIBRARY_INFO.episodeSorting}>Episode Sorting</FieldLabel>
                                    <SelectField value={library.episodeSorting} onChange={e => handleChange('episodeSorting', Number(e.target.value))}>
                                        <option value={0}>Oldest first</option>
                                        <option value={1}>Newest first</option>
                                    </SelectField>
                                </div>
                                <div>
                                    <FieldLabel>Episode Ordering</FieldLabel>
                                    <SelectField value={library.episodeOrder} onChange={e => handleChange('episodeOrder', Number(e.target.value))}>
                                        <option value={0}>TheTVDB</option>
                                        <option value={1}>The Movie Database</option>
                                    </SelectField>
                                    <p className="text-xs text-[var(--vora-text-muted)] mt-1.5">Whose season and episode numbers your file names follow. Online markers are looked up and shared in this order.</p>
                                </div>
                                <div>
                                    <FieldLabel info={LIBRARY_INFO.seasons}>Seasons</FieldLabel>
                                    <SelectField value={library.seasonsDisplay} onChange={e => handleChange('seasonsDisplay', Number(e.target.value))}>
                                        <option value={0}>Show</option>
                                        <option value={1}>Hide for single-season series</option>
                                        <option value={2}>Hide</option>
                                    </SelectField>
                                </div>
                            </div>
                        </div>
                    )}

                    <div className="col-span-full vora-card p-5 flex justify-between items-center">
                        <Button
                            type="button"
                            onClick={handleDelete}
                            variant="danger-soft"
                        >
                            Delete library
                        </Button>

                        <Button type="button" onClick={handleSave} disabled={saving} variant="primary">
                            {saving ? 'Saving…' : 'Save changes'}
                        </Button>
                    </div>
                </div>
            </div>

        </div>
    );
}
