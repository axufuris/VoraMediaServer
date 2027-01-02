import { memo, useDeferredValue, useEffect, useState, useMemo, useCallback, useRef } from 'react';
import { useParams, useNavigate } from 'react-router-dom';
import { libraryService, type LibraryItem, type MediaLibrary } from '../../api/Media/libraryService';
import { collectionService, type CollectionSummary } from '../../api/Collections/collectionService';
import { recommendationService, type RecommendationListVM } from '../../api/Discovery/recommendationService';
import { libraryAdminService } from '../../api/Media/libraryAdminService';
import { useCardsInSteps } from '../../hooks/useCardsInSteps';
import { useLatestCallback } from '../../hooks/useLatestCallback';
import { useSignalREvent } from '../../hooks/useSignalREvent';
import RecommendationRow from '../../components/Media/RecommendationRow';
import { useDialog } from '../../dialogs';
import EmptyState from '../../components/Client/Primitives/EmptyState';
import BookLibraryPage from './Books/BookLibraryPage';
import ComicLibraryPage from './Comics/ComicLibraryPage';
import LibraryHero from '../../components/Client/LibraryHero';
import Tabs from '../../components/Client/Primitives/Tabs';
import MediaCard from '../../components/Client/Primitives/MediaCard';
import MediaGrid from '../../components/Client/Primitives/MediaGrid';
import LetterRail from '../../components/Client/Primitives/LetterRail';
import { StorageKeys } from '../../utils/storageKeys';
import { compareText, sortLibraryItems } from '../../utils/sortLibraryItems';
import { yearOf } from '../../utils/serverTime';
import { errorDetail, isMissingOrForbidden } from '../../utils/apiError';
import LibraryCollectionGrid from '../../components/Collections/LibraryCollectionGrid';
import { withHiddenByAdmin } from '../../components/Collections/hiddenByAdmin';
import { mediaMenuTarget } from '../../components/Media/ItemMenu/mediaItemMenu';
import { profileService, type LibrarySortVM } from '../../api/Users/profileService';
import {
    activeProfileId,
    HOME_VIDEO_SORT_LABELS,
    rememberLibrarySort,
    SORT_KEYS,
    SORT_LABELS,
    startingLibrarySort,
    type LibrarySort,
    type SortDir,
    type SortKey,
} from '../../utils/librarySort';
import Chip from '../../components/Client/Primitives/Chip';
import MenuItem from '../../components/Client/Primitives/MenuItem';
import IconButton from '../../components/Client/Primitives/IconButton';
import { libraryHoldsBooks } from '../../utils/libraryTypes';
import { videoPeopleService, type VideoPerson } from '../../api/Media/videoPeopleService';
import { useSelection, type Selection } from '../../components/Books/Selecting/useSelection';
import PeopleGrid from '../../components/People/PeopleGrid';
import VideoSelectionBar from '../../components/People/VideoSelectionBar';
import { videoHasEveryone } from '../../components/People/people';

type LibraryTabKey = 'library' | 'people' | 'collections' | 'recommendations';

type FilterPreset = 'all' | 'unwatched' | 'inProgress' | 'watched';
type FilterCategory = 'genre' | 'network' | 'year' | 'decade' | 'contentRating';
type Filter =
    | { kind: 'preset'; preset: FilterPreset }
    | { kind: 'category'; category: FilterCategory; value: string }
    | { kind: 'people'; ids: string[] };
type FilterSubmenu = FilterCategory | 'people';

const FILTER_PRESET_LABELS: Record<FilterPreset, string> = {
    all: 'All',
    unwatched: 'Unwatched',
    inProgress: 'In Progress',
    watched: 'Watched',
};

const FILTER_CATEGORY_LABELS: Record<FilterCategory, string> = {
    genre: 'Genre',
    network: 'Network',
    year: 'Year',
    decade: 'Decade',
    contentRating: 'Content Rating',
};

function filterLabel(f: Filter, people: VideoPerson[]): string {
    if (f.kind === 'people') return f.ids.map(id => people.find(person => person.id === id)?.name).filter(Boolean).join(' + ');
    if (f.kind === 'preset') return FILTER_PRESET_LABELS[f.preset];
    return `${FILTER_CATEGORY_LABELS[f.category]}: ${f.value}`;
}

interface LibrarySection {
    letter: string | null;
    items: LibraryItem[];
}

function letterSections(items: LibraryItem[], sortDir: SortDir): LibrarySection[] {
    const groups = new Map<string, LibraryItem[]>();
    for (const item of items) {
        let letter = (item.sortTitle || item.title).charAt(0).toUpperCase();
        if (!/[A-Z]/.test(letter)) letter = '#';
        const group = groups.get(letter);
        if (group) group.push(item);
        else groups.set(letter, [item]);
    }
    const letters = [...groups.keys()].sort();
    if (sortDir === 'desc') letters.reverse();
    return letters.map(letter => ({ letter, items: groups.get(letter) ?? [] }));
}

// About two screens of posters on a large monitor.
const FIRST_CARDS = 80;

function firstCards(sections: LibrarySection[], count: number): LibrarySection[] {
    const first: LibrarySection[] = [];
    let left = count;
    for (const section of sections) {
        if (left <= 0) break;
        first.push(section.items.length <= left ? section : { letter: section.letter, items: section.items.slice(0, left) });
        left -= section.items.length;
    }
    return first;
}

interface LibraryCardActions {
    serverId?: string;
    onOpen: (id: string) => void;
    onChanged: () => void;
    onPick?: (id: string) => void;
}

const LibraryCard = memo(function LibraryCard({ item, picked, serverId, onOpen, onChanged, onPick }: LibraryCardActions & { item: LibraryItem; picked?: boolean }) {
    return (
        <MediaCard
            item={item}
            imageUrl={item.posterUrl}
            isPlayed={item.isPlayed}
            unplayedCount={item.unplayedItemCount}
            picked={onPick && picked}
            onClick={() => (onPick ?? onOpen)(item.id)}
            menu={onPick ? undefined : mediaMenuTarget(item, serverId, { onChanged, onDeleted: onChanged })}
            fill
        />
    );
});

// Every title in the library, which can be thousands of cards. Memoized so the
// toolbar's menus never redraw them. The first screens are drawn at once, the
// rest in steps behind them, and a new order in the background.
const LibraryCards = memo(function LibraryCards({ sections, pickedIds, ...actions }: LibraryCardActions & { sections: LibrarySection[]; pickedIds: Selection['ids'] }) {
    const latest = useDeferredValue(sections);
    const total = useMemo(() => latest.reduce((sum, section) => sum + section.items.length, 0), [latest]);
    const count = useCardsInSteps(total, FIRST_CARDS);
    return firstCards(latest, count).map(({ letter, items }) => {
        const grid = (
            <MediaGrid>
                {items.map(item => <LibraryCard key={item.id} item={item} picked={pickedIds.has(item.id)} {...actions} />)}
            </MediaGrid>
        );
        if (letter === null) return <div key="all">{grid}</div>;
        return (
            <section key={letter} id={`letter-${letter}`} className="mb-10 scroll-mt-24">
                <h2 className="m-0 mb-4 text-base font-semibold" style={{ color: 'var(--vora-text-muted)', letterSpacing: '0.04em' }}>{letter}</h2>
                {grid}
            </section>
        );
    });
});

function LibraryToolbar({
    filter, onFilterChange,
    sortBy, onSortByChange,
    sortDir, onSortDirToggle,
    count,
    showFilterMenu, onToggleFilterMenu,
    showSortMenu, onToggleSortMenu,
    onCloseMenus,
    filterValues,
    filterSubmenu, onFilterSubmenuChange,
    sortLabels,
    people,
    onSelect,
}: {
    filter: Filter;
    onFilterChange: (f: Filter) => void;
    sortBy: SortKey;
    onSortByChange: (s: SortKey) => void;
    sortDir: SortDir;
    onSortDirToggle: () => void;
    count: number;
    showFilterMenu: boolean;
    onToggleFilterMenu: () => void;
    showSortMenu: boolean;
    onToggleSortMenu: () => void;
    onCloseMenus: () => void;
    filterValues: Record<FilterCategory, string[]>;
    filterSubmenu: FilterSubmenu | null;
    onFilterSubmenuChange: (c: FilterSubmenu | null) => void;
    sortLabels: Record<SortKey, string>;
    people: VideoPerson[];
    onSelect?: () => void;
}) {
    const presetOptions: FilterPreset[] = ['all', 'unwatched', 'inProgress', 'watched'];
    const categoryOptions: FilterCategory[] = ['genre', 'network', 'year', 'decade', 'contentRating'];
    const sortOptions = SORT_KEYS;

    const isPresetActive = (p: FilterPreset) => filter.kind === 'preset' && filter.preset === p;
    const isCategoryValueActive = (cat: FilterCategory, value: string) =>
        filter.kind === 'category' && filter.category === cat && filter.value === value;

    const filteredPeople = filter.kind === 'people' ? filter.ids : [];
    const togglePerson = (id: string) => {
        const ids = filteredPeople.includes(id) ? filteredPeople.filter(each => each !== id) : [...filteredPeople, id];
        onFilterChange(ids.length > 0 ? { kind: 'people', ids } : { kind: 'preset', preset: 'all' });
    };

    const closeAndReset = () => { onFilterSubmenuChange(null); onCloseMenus(); };

    return (
        <div className="mb-6 flex flex-wrap items-center gap-2">
            <div className="relative inline-block">
                <Chip size="lg" type="button" onClick={() => { onFilterSubmenuChange(null); onToggleFilterMenu(); }}>
                    {filterLabel(filter, people)}
                    <svg width="10" height="10" viewBox="0 0 24 24" fill="currentColor"><path d="M7 10l5 5 5-5z" /></svg>
                </Chip>
                {showFilterMenu && (
                    <>
                        <div className="fixed inset-0 z-[150]" onClick={closeAndReset} />
                        <div className="vora-panel absolute left-0 mt-2 w-64 overflow-hidden rounded-xl z-[200]">
                            {filterSubmenu === null ? (
                                <div className="py-1 max-h-96 overflow-y-auto">
                                    {presetOptions.map(opt => (
                                        <MenuItem tone={isPresetActive(opt) ? 'accent' : 'default'}
                                            key={opt}
                                            type="button"
                                            onClick={() => { onFilterChange({ kind: 'preset', preset: opt }); closeAndReset(); }}
                                            className="justify-between"
                                        >
                                            <span>{FILTER_PRESET_LABELS[opt]}</span>
                                            {isPresetActive(opt) && (
                                                <svg width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="3"><polyline points="20 6 9 17 4 12" /></svg>
                                            )}
                                        </MenuItem>
                                    ))}
                                    <div className="my-1 border-t" style={{ borderColor: 'var(--vora-border-subtle)' }} />
                                    {people.length > 0 && (
                                        <MenuItem type="button" tone={filteredPeople.length > 0 ? 'accent' : 'default'} onClick={() => onFilterSubmenuChange('people')} className="justify-between">
                                            <span>People</span>
                                            <svg width="12" height="12" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2"><polyline points="9 18 15 12 9 6" /></svg>
                                        </MenuItem>
                                    )}
                                    {categoryOptions.map(cat => {
                                        const values = filterValues[cat];
                                        if (values.length === 0) return null;
                                        return (
                                            <MenuItem
                                                key={cat}
                                                type="button"
                                                onClick={() => onFilterSubmenuChange(cat)}
                                                className="justify-between"
                                            >
                                                <span>{FILTER_CATEGORY_LABELS[cat]}</span>
                                                <svg width="12" height="12" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2"><polyline points="9 18 15 12 9 6" /></svg>
                                            </MenuItem>
                                        );
                                    })}
                                </div>
                            ) : (
                                <div className="py-1 max-h-96 overflow-y-auto">
                                    <MenuItem tone="muted"
                                        type="button"
                                        onClick={() => onFilterSubmenuChange(null)}
                                        className="gap-2 text-xs! font-semibold uppercase tracking-wider"
                                    >
                                        <svg width="12" height="12" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2"><polyline points="15 18 9 12 15 6" /></svg>
                                        {filterSubmenu === 'people' ? 'People' : FILTER_CATEGORY_LABELS[filterSubmenu]}
                                    </MenuItem>
                                    <div className="my-1 border-t" style={{ borderColor: 'var(--vora-border-subtle)' }} />
                                    {filterSubmenu === 'people' ? (
                                        <>
                                            <p className="m-0 px-4 py-1 text-xs" style={{ color: 'var(--vora-text-muted)' }}>Pick several to find the videos they are in together.</p>
                                            {people.map(person => (
                                                <MenuItem key={person.id} type="button" role="checkbox" aria-checked={filteredPeople.includes(person.id)} tone={filteredPeople.includes(person.id) ? 'accent' : 'default'} onClick={() => togglePerson(person.id)} className="justify-between">
                                                    <span className="truncate">{person.name}</span>
                                                    {filteredPeople.includes(person.id) && (
                                                        <svg width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="3"><polyline points="20 6 9 17 4 12" /></svg>
                                                    )}
                                                </MenuItem>
                                            ))}
                                        </>
                                    ) : filterValues[filterSubmenu].map(value => (
                                        <MenuItem tone={isCategoryValueActive(filterSubmenu, value) ? 'accent' : 'default'}
                                            key={value}
                                            type="button"
                                            onClick={() => { onFilterChange({ kind: 'category', category: filterSubmenu, value }); closeAndReset(); }}
                                            className="justify-between"
                                        >
                                            <span>{value}</span>
                                            {isCategoryValueActive(filterSubmenu, value) && (
                                                <svg width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="3"><polyline points="20 6 9 17 4 12" /></svg>
                                            )}
                                        </MenuItem>
                                    ))}
                                </div>
                            )}
                        </div>
                    </>
                )}
            </div>

            <div className="relative inline-block">
                <Chip size="lg" type="button" onClick={onToggleSortMenu}>
                    {sortLabels[sortBy]}
                    <svg width="10" height="10" viewBox="0 0 24 24" fill="currentColor"><path d="M7 10l5 5 5-5z" /></svg>
                </Chip>
                {showSortMenu && (
                    <>
                        <div className="fixed inset-0 z-[150]" onClick={onCloseMenus} />
                        <div className="vora-panel absolute left-0 mt-2 w-52 overflow-hidden rounded-xl z-[200]">
                            <div className="py-1 max-h-96 overflow-y-auto">
                                {sortOptions.map(opt => (
                                    <MenuItem tone={sortBy === opt ? 'accent' : 'default'}
                                        key={opt}
                                        type="button"
                                        onClick={() => { onSortByChange(opt); onCloseMenus(); }}
                                        className="justify-between"
                                    >
                                        <span>{sortLabels[opt]}</span>
                                        {sortBy === opt && (
                                            <svg width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="3"><polyline points="20 6 9 17 4 12" /></svg>
                                        )}
                                    </MenuItem>
                                ))}
                            </div>
                        </div>
                    </>
                )}
            </div>

            <Chip size="lg"
                type="button"
                onClick={onSortDirToggle}
                aria-label={sortDir === 'asc' ? 'Sort ascending — click to reverse' : 'Sort descending — click to reverse'}
                title={sortDir === 'asc' ? 'Ascending' : 'Descending'}
            >
                <svg width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2">
                    {sortDir === 'asc'
                        ? <path d="M12 5v14M5 12l7-7 7 7" />
                        : <path d="M12 19V5M5 12l7 7 7-7" />}
                </svg>
            </Chip>

            <span className="ml-1 text-sm" style={{ color: 'var(--vora-text-muted)' }}>
                {count.toLocaleString()} {count === 1 ? 'item' : 'items'}
            </span>
            {onSelect && <Chip size="lg" type="button" onClick={onSelect}>Select</Chip>}
        </div>
    );
}

function RecommendationsPanel({ providers, libraryId, serverId }: { providers: string[], libraryId: string, serverId?: string }) {
    const requestKey = `${serverId ?? ''}|${libraryId}|${providers.join(',')}`;
    const [loadedFor, setLoadedFor] = useState<{ key: string; results: Record<string, RecommendationListVM[]> } | null>(null);
    const results = loadedFor?.key === requestKey ? loadedFor.results : null;

    const orderedProviders = [...providers].sort((a, b) => {
        if (a === 'openai_recommendations') return -1;
        if (b === 'openai_recommendations') return 1;
        return 0;
    });

    useEffect(() => {
        let cancelled = false;
        Promise.all(providers.map(providerId =>
            recommendationService.getLibraryRecommendations(libraryId, providerId, serverId)
                .then(lists => ({ providerId, lists }))
                .catch(() => ({ providerId, lists: [] as RecommendationListVM[] }))
        )).then(all => {
            if (cancelled) return;
            const map: Record<string, RecommendationListVM[]> = {};
            all.forEach(r => { map[r.providerId] = r.lists; });
            setLoadedFor({ key: requestKey, results: map });
        });
        return () => { cancelled = true; };
    }, [requestKey, providers, libraryId, serverId]);

    if (!results) {
        return (
            <div className="mb-8 px-8 max-md:px-4">
                <div className="vora-skeleton mb-4 h-6 w-48" />
                <div className="flex gap-4 overflow-hidden">
                    {[1, 2, 3, 4, 5, 6].map(i => (
                        <div key={i} className="vora-skeleton h-72 w-48 flex-none" />
                    ))}
                </div>
            </div>
        );
    }

    const totalRows = Object.values(results).reduce((n, lists) => n + lists.length, 0);
    if (totalRows === 0) {
        return (
            <EmptyState
                title="No recommendations yet"
                description="Recommendations are personalized from your viewing. Mark some titles as watched — and, for AI-powered picks, ask your admin to enable AI and generate embeddings — to see rows here."
            />
        );
    }

    return (
        <div className="space-y-10">
            {orderedProviders.flatMap(providerId =>
                [...(results[providerId] ?? [])]
                    .sort((a, b) => a.weight - b.weight)
                    .map((list, index) => (
                        <RecommendationRow key={`${providerId}-${index}`} list={list} serverId={serverId} />
                    ))
            )}
        </div>
    );
}

export default function LibraryPage() {
    const { serverId, id } = useParams<{ serverId?: string, id: string }>();
    const [opened, setOpened] = useState<{ key: string; library: MediaLibrary | null } | null>(null);
    const key = `${serverId ?? ''}|${id ?? ''}`;

    useEffect(() => {
        if (!id) return;
        let current = true;
        libraryService.getLibraryById(id, serverId)
            .then(library => { if (current) setOpened({ key, library }); })
            .catch(() => { if (current) setOpened({ key, library: null }); });
        return () => { current = false; };
    }, [id, serverId, key]);

    if (opened?.key !== key) return <LibrarySkeleton />;
    if (opened.library?.type === 'Comic') return <ComicLibraryPage key={key} library={opened.library} serverId={serverId} />;
    if (opened.library && libraryHoldsBooks(opened.library.type)) return <BookLibraryPage key={key} library={opened.library} serverId={serverId} />;
    return <TitleLibraryPage />;
}

function LibrarySkeleton() {
    return (
        <div>
            <div className="vora-skeleton mb-8 h-[280px] w-full" />
            <div className="px-8 max-md:px-4">
                <div className="vora-skeleton mb-6 h-10 w-64" />
                <MediaGrid>
                    {Array.from({ length: 18 }, (_, i) => <div key={i} className="vora-skeleton aspect-[2/3]" />)}
                </MediaGrid>
            </div>
        </div>
    );
}

function TitleLibraryPage() {
    const dialog = useDialog();
    const { serverId, id } = useParams<{ serverId?: string, id: string }>();
    const navigate = useNavigate();
    const gridRef = useRef<HTMLDivElement | null>(null);

    const [activeTab, setActiveTab] = useState<LibraryTabKey>(() => {
        if (!id) return 'library';
        const saved = localStorage.getItem(`vora_library_tab_${id}`);
        return (saved as LibraryTabKey) || 'library';
    });

    useEffect(() => {
        if (!id) return;
        const saved = localStorage.getItem(`vora_library_tab_${id}`);
        setActiveTab((saved as LibraryTabKey) || 'library');
    }, [id]);

    useEffect(() => {
        if (!id) return;
        localStorage.setItem(`vora_library_tab_${id}`, activeTab);
    }, [id, activeTab]);
    const [items, setItems] = useState<LibraryItem[]>([]);
    const [collections, setCollections] = useState<CollectionSummary[]>([]);
    const visibleCollections = useMemo(() => collections.filter(c => !c.hiddenReason), [collections]);
    const [library, setLibrary] = useState<MediaLibrary | null>(null);
    const [loading, setLoading] = useState(true);
    const [loadFailure, setLoadFailure] = useState<string | null>(null);

    const [providers, setProviders] = useState<string[]>([]);
    const [loadingProviders, setLoadingProviders] = useState(false);
    const [providersFetched, setProvidersFetched] = useState(false);

    const [showMenu, setShowMenu] = useState(false);
    const isAdmin = localStorage.getItem(StorageKeys.isServerAdmin) === 'true';

    const filterKey = id ? `vora_library_filter_${id}` : '';
    const [savedFilter, setFilter] = useState<Filter>(() => {
        const saved = filterKey ? localStorage.getItem(filterKey) : null;
        if (saved) {
            try { return JSON.parse(saved) as Filter; } catch { /* fall through */ }
        }
        return { kind: 'preset', preset: 'all' };
    });
    const libraryType = library?.type;
    const [sortPreference, setSortPreference] = useState<{ serverId?: string; value: LibrarySortVM | null } | null>(null);
    const sortPreferenceLoaded = sortPreference !== null && sortPreference.serverId === serverId;
    useEffect(() => {
        let current = true;
        profileService.getMyLibrarySort(serverId)
            .then(value => { if (current) setSortPreference({ serverId, value }); })
            .catch(() => { if (current) setSortPreference({ serverId, value: null }); });
        return () => { current = false; };
    }, [serverId]);
    const profileSort = sortPreferenceLoaded ? sortPreference.value : null;
    const profileId = useMemo(() => activeProfileId(), []);
    const startingSort = useMemo(
        () => (id ? startingLibrarySort(profileId, id, profileSort, libraryType) : null),
        [profileId, id, profileSort, libraryType]
    );
    const [chosenSort, setChosenSort] = useState<{ libraryId: string; sort: LibrarySort } | null>(null);
    const sort = chosenSort && chosenSort.libraryId === id ? chosenSort.sort : startingSort;
    const sortBy: SortKey = sort?.sortBy ?? 'title';
    const sortDir: SortDir = sort?.sortDir ?? 'asc';
    const chooseSort = (next: LibrarySort) => {
        if (!id) return;
        setChosenSort({ libraryId: id, sort: next });
        rememberLibrarySort(profileId, id, next, profileSort);
    };
    useEffect(() => { if (filterKey) localStorage.setItem(filterKey, JSON.stringify(savedFilter)); }, [savedFilter, filterKey]);
    const [showFilterMenu, setShowFilterMenu] = useState(false);
    const [showSortMenu, setShowSortMenu] = useState(false);
    const [filterSubmenu, setFilterSubmenu] = useState<FilterSubmenu | null>(null);

    const [people, setPeople] = useState<VideoPerson[]>([]);
    const selection = useSelection();
    const filter = useMemo<Filter>(() => {
        if (savedFilter.kind !== 'people') return savedFilter;
        const ids = savedFilter.ids.filter(each => people.some(person => person.id === each));
        return ids.length > 0 ? { kind: 'people', ids } : { kind: 'preset', preset: 'all' };
    }, [savedFilter, people]);

    const loadData = useCallback(async (silent = false) => {
        if (!id) return;
        if (!silent) setLoading(true);

        try {
            const libData = await libraryService.getLibraryById(id, serverId);
            const [peopleData, mediaData, collectionData] = await Promise.all([
                libData.type === 'HomeVideo' ? videoPeopleService.getPeople(id, serverId).catch(() => []) : [],
                libraryService.getLibraryMedia(id, serverId),
                collectionService.getLibraryCollections(id, serverId, isAdmin)
            ]);

            setLibrary(libData);
            setPeople(peopleData);
            setLoadFailure(null);
            setCollections(collectionData);

            setItems(sortLibraryItems(mediaData, 'title', 'asc'));
        } catch (error) {
            console.error(error);
            setLoadFailure(isMissingOrForbidden(error) ? null : errorDetail(error, "The server couldn't load this library"));
        } finally {
            if (!silent) setLoading(false);
        }
    }, [id, serverId, isAdmin]);

    const reloadQuietly = useCallback(() => { void loadData(true); }, [loadData]);
    const openItem = useLatestCallback((itemId: string) => navigate(serverId ? `/server/${serverId}/media/${itemId}` : `/media/${itemId}`));

    useEffect(() => {
        loadData();
    }, [loadData]);

    useEffect(() => {
        if (activeTab === 'recommendations' && id && !providersFetched) {
            setLoadingProviders(true);
            recommendationService.getProviders(serverId)
                .then(data => {
                    setProviders(data);
                    setProvidersFetched(true);
                })
                .catch(console.error)
                .finally(() => setLoadingProviders(false));
        }
    }, [activeTab, id, serverId, providersFetched]);

    useSignalREvent('LibraryUpdated', useCallback((updatedId: string) => {
        if (id && updatedId.toLowerCase() === id.toLowerCase()) loadData(true);
    }, [id, loadData]));

    const holdsVideos = libraryType === 'HomeVideo';
    useSignalREvent('VideoPeopleChanged', useCallback(() => { if (holdsVideos) void loadData(true); }, [holdsVideos, loadData]));

    // Unique values for category-based filters, derived from the loaded library.
    const filterValues = useMemo(() => {
        const genres = new Set<string>();
        const networks = new Set<string>();
        const years = new Set<number>();
        const decades = new Set<number>();
        const contentRatings = new Set<string>();
        for (const i of items) {
            i.genres?.forEach(g => genres.add(g));
            i.networks?.forEach(n => networks.add(n));
            if (i.releaseDate) {
                const y = yearOf(i.releaseDate);
                if (y !== null) {
                    years.add(y);
                    decades.add(Math.floor(y / 10) * 10);
                }
            }
            if (i.contentRating) contentRatings.add(i.contentRating);
        }
        return {
            genre: Array.from(genres).sort(compareText),
            network: Array.from(networks).sort(compareText),
            year: Array.from(years).sort((a, b) => b - a).map(String),
            decade: Array.from(decades).sort((a, b) => b - a).map(d => `${d}s`),
            contentRating: Array.from(contentRatings).sort(compareText),
        };
    }, [items]);

    // Apply filter then sort to the raw items list. Letter grouping only makes sense
    // when sorting by title, so the rendering branch checks sortBy below.
    const visibleItems = useMemo(() => {
        const year = (i: LibraryItem) => yearOf(i.releaseDate);
        const matchesFilter = (i: LibraryItem): boolean => {
            if (filter.kind === 'preset') {
                switch (filter.preset) {
                    case 'unwatched': return i.isPlayed === false || (i.unplayedItemCount ?? 0) > 0;
                    case 'inProgress': return (i.unplayedItemCount ?? 0) > 0 && i.isPlayed !== false;
                    case 'watched': return i.isPlayed === true && (i.unplayedItemCount ?? 0) === 0;
                    case 'all':
                    default: return true;
                }
            }
            if (filter.kind === 'people') return videoHasEveryone(i, filter.ids);
            // category filter
            switch (filter.category) {
                case 'genre':
                    return (i.genres ?? []).includes(filter.value);
                case 'network':
                    return (i.networks ?? []).includes(filter.value);
                case 'year': {
                    const y = year(i);
                    return y !== null && String(y) === filter.value;
                }
                case 'decade': {
                    const y = year(i);
                    if (y === null) return false;
                    const decade = Math.floor(y / 10) * 10;
                    return `${decade}s` === filter.value;
                }
                case 'contentRating':
                    return i.contentRating === filter.value;
            }
        };
        const everything = filter.kind === 'preset' && filter.preset === 'all';
        const filtered = everything ? items : items.filter(matchesFilter);
        // The loaded list is already A to Z.
        return sortBy === 'title' && sortDir === 'asc' ? filtered : sortLibraryItems(filtered, sortBy, sortDir);
    }, [items, filter, sortBy, sortDir]);

    const showAsLetterRail = sortBy === 'title';

    const sections = useMemo<LibrarySection[]>(
        () => (showAsLetterRail ? letterSections(visibleItems, sortDir) : [{ letter: null, items: visibleItems }]),
        [visibleItems, showAsLetterRail, sortDir]
    );
    const availableLetters = useMemo(() => sections.flatMap(section => section.letter ?? []).sort(), [sections]);

    // For the hero we prefer backdrops (item.backgroundUrl) since posters carry overlay
    // badges that look bad as a wash. Fall back to posterUrl only when no backdrop exists.
    const samplePosters = useMemo(() => {
        const backdropItems = items.filter(i => !!i.backgroundUrl);
        const pool = backdropItems.length > 0
            ? backdropItems.map(i => i.backgroundUrl!)
            : items.filter(i => !!i.posterUrl).map(i => i.posterUrl!);
        if (pool.length <= 6) return pool;
        const step = Math.floor(pool.length / 6);
        return Array.from({ length: 6 }, (_, i) => pool[i * step]);
    }, [items]);

    const scrollToLetter = (letter: string) => {
        const element = document.getElementById(`letter-${letter}`);
        if (element) element.scrollIntoView({ behavior: 'smooth', block: 'start' });
    };

    const handleScan = () => { if (id) { libraryAdminService.triggerScan(id, serverId); setShowMenu(false); } };
    const handleRefresh = () => { if (id) { libraryAdminService.refreshMetadata(id, false, serverId); setShowMenu(false); } };
    const handleAnalyze = () => { if (id) { libraryAdminService.analyzeLibrary(id, false, serverId); setShowMenu(false); } };
    const handleEmptyTrash = async () => { await dialog.alert('Empty Trash is not implemented yet.'); setShowMenu(false); };

    const handleDelete = async () => {
        if (!id) return;
        if (await dialog.confirm({
            title: 'Delete library?',
            message: 'This will remove all associated media records from Vora. Your physical files on disk will NOT be touched.',
            confirmText: 'Delete',
            tone: 'danger',
        })) {
            try {
                await libraryAdminService.deleteLibrary(id, serverId);
                navigate('/');
            } catch (err) {
                await dialog.alert('Failed to delete library. Please check the console.');
                console.error(err);
            }
        }
        setShowMenu(false);
    };

    const shownTab = activeTab === 'people' && !holdsVideos ? 'library' : activeTab;

    if (loading || !sortPreferenceLoaded) {
        return <LibrarySkeleton />;
    }
    if (!library) {
        return loadFailure ? (
            <EmptyState title="Couldn't load this library" description={loadFailure} />
        ) : (
            <EmptyState
                title="Library not found"
                description="The library you tried to open doesn't exist or you don't have access to it."
            />
        );
    }

    const adminMenu = isAdmin && (
        <div className="relative inline-block">
            <IconButton shape="square" surface="raised"
                type="button"
                onClick={() => setShowMenu(s => !s)}
                aria-label="Library actions"
                className="h-10 w-10"
            >
                <svg width="18" height="18" viewBox="0 0 24 24" fill="currentColor"><path d="M12 8c1.1 0 2-.9 2-2s-.9-2-2-2-2 .9-2 2 .9 2 2 2zm0 2c-1.1 0-2 .9-2 2s.9 2 2 2 2-.9 2-2-.9-2-2-2zm0 6c-1.1 0-2 .9-2 2s.9 2 2 2 2-.9 2-2-.9-2-2-2z" /></svg>
            </IconButton>
            {showMenu && (
                <>
                    <div className="fixed inset-0 z-[150]" onClick={() => setShowMenu(false)} />
                    <div
                        className="vora-panel absolute right-0 mt-2 w-56 overflow-hidden rounded-xl z-[200]"
                    >
                        <div className="py-1">
                            <MenuItem type="button" onClick={() => { navigate(`/admin/libraries/${id}/manage`); setShowMenu(false); }}>Edit</MenuItem>
                            <MenuItem type="button" onClick={handleScan}>Scan library files</MenuItem>
                            <MenuItem type="button" onClick={handleRefresh}>Refresh metadata</MenuItem>
                            <MenuItem type="button" onClick={handleAnalyze}>Analyze</MenuItem>
                            <div className="border-t" style={{ borderColor: 'var(--vora-border-subtle)' }} />
                            <MenuItem type="button" onClick={handleEmptyTrash}>Empty trash</MenuItem>
                            <MenuItem tone="danger" type="button" onClick={handleDelete} className="font-medium">Delete library</MenuItem>
                        </div>
                    </div>
                </>
            )}
        </div>
    );

    return (
        <div className="min-h-full pb-20">
            <LibraryHero
                library={library}
                totalItems={items.length}
                totalCollections={visibleCollections.length}
                samplePosters={samplePosters}
                actions={adminMenu}
            />

            <div className="pt-2 px-8 max-md:px-4">
                <Tabs<LibraryTabKey>
                    tabs={[
                        { key: 'library', label: 'Library' },
                        ...(holdsVideos ? [{ key: 'people' as const, label: 'People' }] : []),
                        { key: 'collections', label: 'Collections', badge: visibleCollections.length > 0 ? <span className="rounded-full px-1.5 py-0.5 text-[10px] font-semibold" style={{ background: 'var(--vora-accent-soft)', color: 'var(--vora-accent-text)' }}>{visibleCollections.length}</span> : undefined },
                        { key: 'recommendations', label: 'For You' },
                    ]}
                    active={shownTab}
                    onChange={setActiveTab}
                />
            </div>

            {shownTab === 'people' && <div className="px-8 max-md:px-4 pt-6"><PeopleGrid people={people} serverId={serverId} onChanged={reloadQuietly} /></div>}

            {shownTab === 'library' && (
                <div className="relative pl-8 pr-14 pt-6 max-md:pl-4 max-md:pr-9" ref={gridRef}>
                    {items.length === 0 ? (
                        <EmptyState
                            title="This library is empty"
                            description={isAdmin ? "Run a scan from the menu to import media from the configured folders." : "Ask your server admin to scan in some media."}
                        />
                    ) : (
                        <>
                            {selection.isOn ? <VideoSelectionBar videos={visibleItems} people={people} selection={selection} serverId={serverId} onChanged={reloadQuietly} /> : <LibraryToolbar
                                filter={filter}
                                onFilterChange={setFilter}
                                sortBy={sortBy}
                                onSortByChange={next => chooseSort({ sortBy: next, sortDir })}
                                sortDir={sortDir}
                                onSortDirToggle={() => chooseSort({ sortBy, sortDir: sortDir === 'asc' ? 'desc' : 'asc' })}
                                count={visibleItems.length}
                                showFilterMenu={showFilterMenu}
                                onToggleFilterMenu={() => { setShowFilterMenu(v => !v); setShowSortMenu(false); }}
                                showSortMenu={showSortMenu}
                                onToggleSortMenu={() => { setShowSortMenu(v => !v); setShowFilterMenu(false); }}
                                onCloseMenus={() => { setShowFilterMenu(false); setShowSortMenu(false); setFilterSubmenu(null); }}
                                filterValues={filterValues}
                                filterSubmenu={filterSubmenu}
                                onFilterSubmenuChange={setFilterSubmenu}
                                sortLabels={holdsVideos ? HOME_VIDEO_SORT_LABELS : SORT_LABELS}
                                people={people}
                                onSelect={isAdmin && holdsVideos ? selection.start : undefined}
                            />}
                            {visibleItems.length === 0 ? (
                                <EmptyState
                                    title="No items match this filter"
                                    description="Try a different filter, or switch back to 'All'."
                                />
                            ) : (
                                <LibraryCards sections={sections} serverId={serverId} onOpen={openItem} onChanged={reloadQuietly} pickedIds={selection.ids} onPick={selection.isOn ? selection.toggle : undefined} />
                            )}
                        </>
                    )}
                    {showAsLetterRail && availableLetters.length > 0 && (
                        <aside className="fixed right-2 top-1/2 z-20 -translate-y-1/2">
                            <LetterRail available={availableLetters} onJump={scrollToLetter} />
                        </aside>
                    )}
                </div>
            )}

            {activeTab === 'collections' && (
                <div className="px-8 max-md:px-4 pt-6">
                    <LibraryCollectionGrid
                        collections={collections}
                        isAdmin={isAdmin}
                        serverId={serverId}
                        onOpen={collection => navigate(serverId ? `/server/${serverId}/collection/${collection.id}` : `/collection/${collection.id}`)}
                        onHiddenChanged={(collection, hidden) => {
                            setCollections(prev => withHiddenByAdmin(prev, collection.id, hidden));
                            if (id) collectionService.getLibraryCollections(id, serverId, isAdmin).then(setCollections).catch(console.error);
                        }}
                        empty={(
                            <EmptyState
                                title="No collections in this library yet"
                                description="Collections group related media — like a movie franchise or a curated set."
                            />
                        )}
                    />
                </div>
            )}

            {activeTab === 'recommendations' && (
                <div className="pt-6">
                    {loadingProviders ? (
                        <div className="px-8 max-md:px-4">
                            <div className="vora-skeleton mb-4 h-6 w-48" />
                            <div className="vora-skeleton h-72 w-full" />
                        </div>
                    ) : providers.length === 0 ? (
                        <EmptyState
                            title="No recommendation engines enabled"
                            description="Ask your server admin to enable a recommendation provider in the admin Plugins page."
                        />
                    ) : (
                        <RecommendationsPanel providers={providers} libraryId={id!} serverId={serverId} />
                    )}
                </div>
            )}
        </div>
    );
}
