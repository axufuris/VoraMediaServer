import { useState, useEffect } from 'react';
import { useNavigate, useParams } from 'react-router-dom';
import { libraryAdminService, type CreateLibraryRequest } from '../../../api/Media/libraryAdminService';
import { libraryTypeToName } from '../../../utils/libraryTypes';
import { pluginAdminService, type PluginOptionVM } from '../../../api/System/pluginAdminService';
import { systemSettingsAdminService } from '../../../api/System/systemSettingsAdminService';
import { PROVIDER_PREFERENCES, keepOrPick } from '../../../utils/libraryProviderDefaults';
import { useDialog } from '../../../dialogs';
import IconSelect, { type IconSelectOption } from '../../../components/Common/IconSelect';
import { renderNavIcon } from '../../../layouts/parts/navIcons';
import PageHeader from '../../../components/Admin/Primitives/PageHeader';
import FolderPathInput from '../../../components/Admin/FolderBrowser/FolderPathInput';
import MinimumCollectionSizeField from '../../../components/Admin/Libraries/MinimumCollectionSizeField';
import DefaultAgeRatingField from '../../../components/Admin/Libraries/DefaultAgeRatingField';
import LocalFilesFields from '../../../components/Admin/Libraries/LocalFilesFields';
import ReadAlongFields from '../../../components/Admin/Libraries/ReadAlongFields';
import SkipMarkerFields from '../../../components/Admin/Libraries/SkipMarkerFields';
import { looksOnline } from '../../../components/Admin/Libraries/markerSources';
import FieldLabel from '../../../components/Admin/Primitives/FieldLabel';
import WithInfo from '../../../components/Admin/Primitives/WithInfo';
import { bookLibraryTexts, LIBRARY_INFO } from '../../../components/Admin/Libraries/libraryFieldInfo';
import BookFileNamesFields, { type BookLibraryType } from '../../../components/Admin/Libraries/BookFileNamesFields';
import ExcludeFiltersFields from '../../../components/Admin/Libraries/ExcludeFiltersFields';
import SharedFoldersNotice, { type LeftOutElsewhere } from '../../../components/Admin/Libraries/SharedFoldersNotice';
import Button from '../../../components/Client/Primitives/Button';
import { SelectField, TextField } from '../../../components/Client/Primitives/Field';
import Checkbox from '../../../components/Admin/Primitives/Checkbox';
import CheckboxRow from '../../../components/Admin/Primitives/CheckboxRow';
import { CARD_COLUMNS } from '../../../components/Admin/Primitives/wideLayout';

const BOOK_TYPES = [6, 7, 8];
const BOOK_TYPE_NAMES: Record<number, BookLibraryType> = { 6: 'EBook', 7: 'Audiobook', 8: 'Comic' };

const MEDIA_TYPE_OPTIONS: IconSelectOption<number>[] = [
    { value: 1, label: 'Movies', icon: renderNavIcon('Movie', 'w-5 h-5') },
    { value: 2, label: 'TV Shows', icon: renderNavIcon('TvShow', 'w-5 h-5') },
    { value: 3, label: 'Music', icon: renderNavIcon('Music', 'w-5 h-5') },
    { value: 4, label: 'Other Videos', icon: renderNavIcon('HomeVideo', 'w-5 h-5') },
    { value: 6, label: 'E-books', icon: renderNavIcon('EBook', 'w-5 h-5') },
    { value: 7, label: 'Audiobooks', icon: renderNavIcon('Audiobook', 'w-5 h-5') },
    { value: 8, label: 'Comics', icon: renderNavIcon('Comic', 'w-5 h-5') },
];

function SectionHeading({ info, infoLabel = '', children }: { info?: string, infoLabel?: string, children: React.ReactNode }) {
    return (
        <div className="pb-2 border-b border-[var(--vora-border-subtle)]">
            <WithInfo label={infoLabel} info={info}>
                <h2 className="text-base font-semibold text-[var(--vora-text-primary)]">{children}</h2>
            </WithInfo>
        </div>
    );
}

export default function CreateLibrary() {
    const dialog = useDialog();
    const { serverId } = useParams<{ serverId?: string }>();
    const navigate = useNavigate();
    const [saving, setSaving] = useState(false);
    const [newPath, setNewPath] = useState('');
    const [leftOutElsewhere, setLeftOutElsewhere] = useState<LeftOutElsewhere[]>([]);
    const [providers, setProviders] = useState<PluginOptionVM[]>([]);
    const [ratingProviders, setRatingProviders] = useState<PluginOptionVM[]>([]);
    const [artworkProviders, setArtworkProviders] = useState<PluginOptionVM[]>([]);

    const [library, setLibrary] = useState<CreateLibraryRequest>({
        name: '',
        type: 1,
        folderPaths: [],
        excludeFilters: [],
        metadataProviderId: 'tmdb_metadata',
        thirdPartyRating1ProviderId: 'omdb_imdb',
        thirdPartyRating2ProviderId: 'mdblist_rotten_tomatoes',
        artworkProviderId: 'tmdb_artwork',
        enableRealTimeWatching: true,
        findExtras: true,
        onlyShowTrailers: false,
        enableVideoPreviewThumbnails: false,
        enableCreditsDetection: true,
        enablePreviewDetection: false,
        minimumCollectionSize: 3,
        episodeSorting: 0,
        episodeOrder: 0,
        useSeasonTitles: true,
        seasonsDisplay: 0,
        enableIntroDetection: true,
        markerSource: 'OnlinePreferred',
        findMarkersOnPlayback: false,
        localMetadataMode: 0,
        preferLocalArtwork: false,
    });

    // Refetched when the type changes rather than filtered in place, so the one
    // rule that decides which plugins apply to a kind stays on the server.
    const libraryTypeName = libraryTypeToName(library.type);

    useEffect(() => {
        Promise.all([
            pluginAdminService.getMetadataProviders(serverId, libraryTypeName),
            pluginAdminService.getRatingsProviders(serverId, libraryTypeName),
            pluginAdminService.getArtworkProviders(serverId, libraryTypeName),
        ]).then(([meta, ratings, artwork]) => {
            setProviders(meta);
            setRatingProviders(ratings);
            setArtworkProviders(artwork);
            setLibrary(prev => {
                const preferences = PROVIDER_PREFERENCES[prev.type];
                if (!preferences) return prev;
                const rating1 = keepOrPick(prev.thirdPartyRating1ProviderId ?? '', ratings, preferences.rating1);
                return {
                    ...prev,
                    metadataProviderId: keepOrPick(prev.metadataProviderId ?? '', meta, preferences.metadata) || prev.metadataProviderId,
                    thirdPartyRating1ProviderId: rating1,
                    thirdPartyRating2ProviderId: keepOrPick(prev.thirdPartyRating2ProviderId ?? '', ratings, preferences.rating2, rating1),
                    artworkProviderId: keepOrPick(prev.artworkProviderId ?? '', artwork, preferences.artwork),
                };
            });
        }).catch(console.error);
    }, [serverId, libraryTypeName]);

    useEffect(() => {
        systemSettingsAdminService.getServerSettings(serverId)
            .then(settings => setLibrary(prev => ({
                ...prev,
                enableVideoPreviewThumbnails: settings.videoThumbnailGeneration > 0,
                enableIntroDetection: settings.runDetections > 0 || looksOnline(prev.markerSource),
                enableCreditsDetection: settings.runDetections > 0 || looksOnline(prev.markerSource),
            })))
            .catch(() => { });
    }, [serverId]);

    const handleChange = <K extends keyof CreateLibraryRequest>(field: K, value: CreateLibraryRequest[K]) => {
        setLibrary({ ...library, [field]: value });
    };

    const handleTypeChange = (newType: number) => {
        const updates: Partial<CreateLibraryRequest> = { type: newType, scannerRegex: undefined, hideProtectedBooks: false };

        if (newType === 1) {
            updates.metadataProviderId = 'tmdb_metadata';
            updates.thirdPartyRating1ProviderId = 'omdb_imdb';
            updates.thirdPartyRating2ProviderId = 'mdblist_rotten_tomatoes';
            updates.artworkProviderId = 'tmdb_artwork';
        } else if (newType === 2) {
            updates.metadataProviderId = 'tvdb_metadata';
            updates.thirdPartyRating1ProviderId = 'omdb_imdb';
            updates.thirdPartyRating2ProviderId = 'mdblist_rotten_tomatoes';
            updates.artworkProviderId = 'tvdb_artwork';
        } else if (newType === 3 || newType === 4 || BOOK_TYPES.includes(newType)) {
            updates.metadataProviderId = 'local_metadata';
            updates.thirdPartyRating1ProviderId = '';
            updates.thirdPartyRating2ProviderId = '';
            updates.artworkProviderId = '';
        }
        if (!BOOK_TYPES.includes(newType)) updates.defaultAgeRating = null;

        setLibrary(prev => ({ ...prev, ...updates }));
    };

    const addPath = async (path: string): Promise<boolean> => {
        const trimmed = path.trim();
        if (!trimmed) return false;
        if (library.folderPaths.includes(trimmed)) {
            await dialog.alert('This path is already in the library.');
            return false;
        }
        handleChange('folderPaths', [...library.folderPaths, trimmed]);
        return true;
    };

    const handleAddPath = async () => {
        if (await addPath(newPath)) setNewPath('');
    };

    const handleRemovePath = (pathToRemove: string) => {
        handleChange('folderPaths', library.folderPaths.filter(p => p !== pathToRemove));
    };

    const handleSave = async () => {
        if (!library.name.trim()) {
            await dialog.alert('Library name is required.');
            return;
        }

        setSaving(true);
        try {
            await libraryAdminService.createLibrary(library, serverId);
            try {
                for (const { libraryId, folderPath } of leftOutElsewhere) await libraryAdminService.leaveOutFolder(libraryId, folderPath, serverId);
                await dialog.alert('Library created. The initial scan has started in the background.');
            } catch (error) {
                console.error(error);
                await dialog.alert('Library created, but a folder could not be left out of the other library. You can do that on the other library’s own page.');
            }
            navigate(serverId ? `/admin/server/${serverId}/libraries` : '/admin/libraries');
        } catch (err) {
            await dialog.alert('Failed to create library.');
            console.error(err);
        } finally {
            setSaving(false);
        }
    };

    // The lists are already narrowed to this library type by the server, so there
    // is nothing left to filter here.
    const availableMetadataProviders = providers;
    const availableRatingProviders = ratingProviders;
    const availableArtworkProviders = artworkProviders;

    const isTvShow = library.type === 2;
    const isBooks = BOOK_TYPES.includes(library.type);
    const isComic = library.type === 8;
    const bookTexts = bookLibraryTexts(libraryTypeName);
    const bookType = BOOK_TYPE_NAMES[library.type] as BookLibraryType | undefined;
    const showVideoOptions = library.type === 1 || library.type === 2;
    const showVideoPreviewThumbnails = library.type === 1 || library.type === 2 || library.type === 4;
    const backUrl = serverId ? `/admin/server/${serverId}/libraries` : '/admin/libraries';

    return (
        <div data-vora-page="">
            <PageHeader
                title="Create Library"
                breadcrumb={
                    <Button type="button" onClick={() => navigate(backUrl)} variant="link">
                        ← Back to libraries
                    </Button>
                }
                actions={
                    <Button
                        type="button"
                        onClick={handleSave}
                        disabled={saving}
                        variant="primary"
                    >
                        {saving ? 'Creating…' : 'Create library'}
                    </Button>
                }
            />

            <div className="px-8 max-md:px-4 pb-10 pt-6">
                <div className={CARD_COLUMNS}>
                    <div className="vora-card p-6 space-y-6">
                        <SectionHeading>General</SectionHeading>

                        <div className="grid grid-cols-1 md:grid-cols-2 gap-6">
                            <div>
                                <FieldLabel info={LIBRARY_INFO.name}>Library Name</FieldLabel>
                                <TextField
                                    type="text"
                                    value={library.name}
                                    onChange={e => handleChange('name', e.target.value)}
                                    placeholder={bookTexts?.nameExample ?? 'e.g. Movies, Kids TV'}
                                />
                            </div>
                            <div>
                                <FieldLabel info={LIBRARY_INFO.mediaType}>Media Type</FieldLabel>
                                <IconSelect<number>
                                    value={library.type}
                                    options={MEDIA_TYPE_OPTIONS}
                                    onChange={handleTypeChange}
                                />
                            </div>
                        </div>

                        {!isBooks && (
                            <div>
                                <FieldLabel info={LIBRARY_INFO.metadataProvider}>Metadata Provider</FieldLabel>
                                <SelectField
                                    value={library.metadataProviderId}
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
                                isEbookLibrary={library.type === 6}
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

                        {showVideoOptions && (
                            <LocalFilesFields
                                mode={library.localMetadataMode}
                                preferLocalArtwork={library.preferLocalArtwork}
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
                                <p className="text-sm text-[var(--vora-text-muted)] italic">No folder paths added yet. Add at least one path to scan media.</p>
                            )}

                            <div className="flex gap-2 mt-3 flex-wrap">
                                <div className="flex-1 min-w-[260px]">
                                    <FolderPathInput
                                        value={newPath}
                                        onChange={setNewPath}
                                        onBrowseSelect={path => { void addPath(path); }}
                                        onEnter={handleAddPath}
                                        placeholder={`Pick or paste a folder (e.g. ${bookTexts?.folderExample ?? '/media/movies'})`}
                                        serverId={serverId}
                                        modalTitle="Add library folder"
                                    />
                                </div>
                                <Button type="button" onClick={handleAddPath}>
                                    Add path
                                </Button>
                            </div>
                            <SharedFoldersNotice
                                type={libraryTypeName ?? ''}
                                folderPaths={library.folderPaths}
                                excludeFilters={library.excludeFilters}
                                leftOutElsewhere={leftOutElsewhere}
                                onLeaveOutElsewhere={setLeftOutElsewhere}
                                onLeaveOutHere={path => handleChange('excludeFilters', [...(library.excludeFilters ?? []), path])}
                                serverId={serverId}
                            />
                        </div>

                        {bookType && (
                            <>
                                <SectionHeading>File names</SectionHeading>
                                <BookFileNamesFields
                                    key={bookType}
                                    type={bookType}
                                    folderPaths={library.folderPaths}
                                    excludeFilters={library.excludeFilters ?? []}
                                    scannerRegex={library.scannerRegex}
                                    onScannerRegexChange={pattern => handleChange('scannerRegex', pattern)}
                                    serverId={serverId}
                                />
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
                            {bookType === 'EBook' && <CheckboxRow checked={library.hideProtectedBooks ?? false} onChange={v => handleChange('hideProtectedBooks', v)} label="Hide protected books" info={LIBRARY_INFO.hideProtectedBooks} />}
                            {isTvShow && <CheckboxRow checked={library.useSeasonTitles} onChange={v => handleChange('useSeasonTitles', v)} label="Use season titles" info={LIBRARY_INFO.useSeasonTitles} />}
                            {showVideoOptions && <CheckboxRow checked={library.enableIntroDetection} onChange={v => handleChange('enableIntroDetection', v)} label={isTvShow ? 'Enable intro detection' : 'Enable intro detection (studio logos and opening titles)'} info={LIBRARY_INFO.introDetection} />}
                            {showVideoOptions && <CheckboxRow checked={library.enableCreditsDetection} onChange={v => handleChange('enableCreditsDetection', v)} label="Enable credits detection" info={LIBRARY_INFO.creditsDetection} />}
                            {isTvShow && <CheckboxRow checked={library.enablePreviewDetection} onChange={v => handleChange('enablePreviewDetection', v)} label="Enable next-episode preview skips" info={LIBRARY_INFO.previewDetection} />}
                        </div>

                        {showVideoOptions && (
                            <SkipMarkerFields
                                source={library.markerSource}
                                serverId={serverId}
                                onSourceChange={source => handleChange('markerSource', source)}
                                findOnPlaybackSwitch={<CheckboxRow checked={library.findMarkersOnPlayback} onChange={v => handleChange('findMarkersOnPlayback', v)} label="Look up markers when a title that hasn’t been looked up yet starts playing" />}
                            />
                        )}

                        {showVideoOptions && (
                            <div className="grid grid-cols-1 md:grid-cols-2 gap-6">
                                <MinimumCollectionSizeField value={library.minimumCollectionSize} onChange={v => handleChange('minimumCollectionSize', v)} />
                            </div>
                        )}

                    </div>

                    {isTvShow && (
                        <div className="vora-card p-6 space-y-6">
                            <SectionHeading>TV Show Settings</SectionHeading>

                            <div className="grid grid-cols-1 md:grid-cols-2 gap-6">
                                <div>
                                    <FieldLabel info={LIBRARY_INFO.episodeSorting}>Episode Sorting</FieldLabel>
                                    <SelectField
                                        value={library.episodeSorting}
                                        onChange={e => handleChange('episodeSorting', Number(e.target.value))}
                                    >
                                        <option value={0}>Oldest first</option>
                                        <option value={1}>Newest first</option>
                                    </SelectField>
                                </div>
                                <div>
                                    <FieldLabel>Episode Ordering</FieldLabel>
                                    <SelectField
                                        value={library.episodeOrder}
                                        onChange={e => handleChange('episodeOrder', Number(e.target.value))}
                                    >
                                        <option value={0}>TheTVDB</option>
                                        <option value={1}>The Movie Database</option>
                                    </SelectField>
                                    <p className="text-xs text-[var(--vora-text-muted)] mt-1.5">Whose season and episode numbers your file names follow. Online markers are looked up and shared in this order.</p>
                                </div>
                                <div>
                                    <FieldLabel info={LIBRARY_INFO.seasons}>Seasons</FieldLabel>
                                    <SelectField
                                        value={library.seasonsDisplay}
                                        onChange={e => handleChange('seasonsDisplay', Number(e.target.value))}
                                    >
                                        <option value={0}>Show</option>
                                        <option value={1}>Hide for single-season series</option>
                                        <option value={2}>Hide</option>
                                    </SelectField>
                                </div>
                            </div>
                        </div>
                    )}
                </div>
            </div>
        </div>
    );
}
