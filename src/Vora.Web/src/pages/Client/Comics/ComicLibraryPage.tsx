import { useEffect, useState } from 'react';
import { useNavigate, useSearchParams } from 'react-router-dom';
import { playlistService } from '../../../api/Collections/playlistService';
import { comicService, type ComicIssueItem, type ComicPerson, type ComicSeriesItem, type ComicSeriesQuery, type ComicSeriesSort } from '../../../api/Comics/comicService';
import type { CatalogCredit } from '../../../api/Books/bookService';
import type { MediaLibrary } from '../../../api/Media/libraryService';
import BookLibraryMenu from '../../../components/Books/BookLibraryMenu';
import BookToolbar from '../../../components/Books/BookToolbar';
import SelectionBar from '../../../components/Books/Selecting/SelectionBar';
import { useSelection } from '../../../components/Books/Selecting/useSelection';
import { readLibraryView, statusQuery, type LibraryView } from '../../../components/Books/bookView';
import { FavoriteButton } from '../../../components/Books/BookGroupGrids';
import CatalogCredits from '../../../components/Books/CatalogCredits';
import HistoryButton from '../../../components/Books/HistoryButton';
import UnreadableFiles from '../../../components/Books/UnreadableFiles';
import MisnamedFiles from '../../../components/Comics/MisnamedFiles';
import LibraryCollections from '../../../components/Collections/LibraryCollections';
import LibraryHero from '../../../components/Client/LibraryHero';
import { useNameActions } from '../../../components/Books/Editing/useNameActions';
import { HeroMoreButton } from '../../../components/Client/Primitives/DetailHero';
import { tidyMenu } from '../../../components/Client/Primitives/menuEntries';
import { isServerAdmin } from '../../../utils/isServerAdmin';
import Button from '../../../components/Client/Primitives/Button';
import EmptyState from '../../../components/Client/Primitives/EmptyState';
import MediaCard from '../../../components/Client/Primitives/MediaCard';
import MediaGrid from '../../../components/Client/Primitives/MediaGrid';
import Tabs from '../../../components/Client/Primitives/Tabs';
import { ComicIssueGrid } from '../../../components/Comics/ComicIssues';
import ComicSeriesGrid from '../../../components/Comics/ComicSeriesGrid';
import FavoriteComics from '../../../components/Comics/FavoriteComics';
import { topicParams } from '../../../components/Comics/comicPaths';
import { useComicChanges } from '../../../components/Comics/useComicChanges';
import { useOpenedMenu } from '../../../components/Comics/useOpenedMenu';
import { useDialog } from '../../../dialogs';
import { useCardsInSteps } from '../../../hooks/useCardsInSteps';
import { LibraryReadingForYou } from '../../../components/Media/ReadingForYou';
import { useFavorites } from '../../../hooks/useFavorites';
import { useFeatureFlags } from '../../../hooks/useFeatureFlags';
import { errorDetail } from '../../../utils/apiError';
import { issueCount, seriesCount } from '../../../utils/comicLabels';
import { LIBRARY_TYPE_LABELS } from '../../../utils/libraryTypes';
import { isDrawnCover } from '../../../utils/thumbnails';

type TileTab = 'arcs' | 'characters' | 'publishers' | 'creators';
type ComicTab = 'series' | 'collections' | 'favorites' | 'for-you' | TileTab;

const TABS: readonly { key: ComicTab; label: string }[] = [
    { key: 'series', label: 'Series' },
    { key: 'arcs', label: 'Story arcs' },
    { key: 'characters', label: 'Characters' },
    { key: 'publishers', label: 'Publishers' },
    { key: 'creators', label: 'Creators' },
    { key: 'collections', label: 'Collections' },
    { key: 'favorites', label: 'Favorites' },
    { key: 'for-you', label: 'For You' },
];

const SORTS: readonly { value: ComicSeriesSort; label: string }[] = [
    { value: 'Title', label: 'Name' },
    { value: 'StartYear', label: 'Start year' },
    { value: 'RecentlyAdded', label: 'Date added' },
    { value: 'RecentlyRead', label: 'Recently read' },
];

const LOAD_FAILED = "The server couldn't load this library";
const SAMPLE_COVERS = 6;

const startsDescending = (sort: ComicSeriesSort): boolean => sort === 'RecentlyAdded' || sort === 'RecentlyRead';

interface Tile {
    id: string;
    title: string;
    line: string;
    imageUrl?: string | null;
    narrowsTo: Record<string, string>;
}

type Shown =
    | { kind: 'series'; series: ComicSeriesItem[] }
    | { kind: 'issues'; issues: ComicIssueItem[] }
    | { kind: 'tiles'; tiles: Tile[]; credits: CatalogCredit[] };

const creatorTile = ({ id, name, roles, imageUrl }: ComicPerson): Tile =>
    ({ id, title: name, line: roles.join(', '), imageUrl, narrowsTo: { person: id, name } });

async function loadCredits(tab: TileTab, libraryId: string, serverId?: string): Promise<CatalogCredit[]> {
    if (tab === 'publishers') return [];
    const credits = await comicService.getPictureCredits(libraryId, serverId);
    return credits?.[tab === 'arcs' ? 'storyArcs' : tab] ?? [];
}

async function loadTiles(tab: TileTab, libraryId: string, serverId?: string): Promise<Tile[]> {
    if (tab === 'publishers') {
        return (await comicService.getPublishers(libraryId, serverId))
            .map(({ name, coverUrl, series }) => ({ id: name, title: name, line: seriesCount(series), imageUrl: coverUrl, narrowsTo: { publisher: name, name } }));
    }
    if (tab === 'creators') {
        return (await comicService.getPeople(libraryId, serverId)).map(creatorTile);
    }
    return (await comicService.getTopics(libraryId, tab === 'arcs' ? 'StoryArc' : 'Character', serverId))
        .map(topic => ({ id: topic.id, title: topic.name, line: tab === 'arcs' ? issueCount(topic.issues) : seriesCount(topic.series), imageUrl: topic.imageUrl, narrowsTo: topicParams(topic) }));
}

export default function ComicLibraryPage({ library, serverId }: { library: MediaLibrary; serverId?: string }) {
    const navigate = useNavigate();
    const dialog = useDialog();
    const [savingPlaylist, setSavingPlaylist] = useState(false);
    const { favorites } = useFavorites(serverId);
    const flags = useFeatureFlags();
    const tabs = TABS.filter(tab => (tab.key !== 'favorites' || favorites) && (tab.key !== 'for-you' || flags.forYou));
    const [params, setParams] = useSearchParams();
    const tabKey = `vora_library_tab_${library.id}`;
    const viewKey = `vora_library_filter_${library.id}`;
    const arcId = params.get('arc') ?? undefined;
    const topicId = params.get('topic') ?? undefined;
    const personId = params.get('person') ?? undefined;
    const publisher = params.get('publisher') ?? undefined;
    const narrowed = [arcId, topicId, personId, publisher].some(value => value !== undefined);
    const [lastTab, setLastTab] = useState(() => localStorage.getItem(tabKey));
    const savedTab = tabs.find(tab => tab.key === (params.get('tab') ?? lastTab))?.key;
    const tab: ComicTab = narrowed ? 'series' : savedTab ?? 'series';

    const isAdmin = isServerAdmin();
    const [view, setView] = useState<LibraryView<ComicSeriesSort>>(() => readLibraryView(localStorage.getItem(viewKey), SORTS, isAdmin));
    const selection = useSelection();
    const [search, setSearch] = useState('');
    const wantedSearch = search.trim();
    const [loaded, setLoaded] = useState<{ place: string; shown: Shown } | null>(null);
    const [failure, setFailure] = useState<string | null>(null);
    const [samples, setSamples] = useState<{ total: number; covers: string[] }>({ total: 0, covers: [] });
    const [version, reload, whileHeld] = useComicChanges(library.id);
    const names = useNameActions({
        serverId,
        onChanged: renamed => {
            if (renamed) setParams(known => ({ ...Object.fromEntries(known), name: renamed }), { replace: true });
            reload();
        },
    });

    const query: ComicSeriesQuery = {
        libraryId: library.id,
        topicId,
        personId,
        publisher,
        search: wantedSearch || undefined,
        ...statusQuery(view.status),
        sort: view.sort,
        descending: view.descending,
    };
    const queryKey = JSON.stringify(query);
    const place = [tab, arcId, topicId, personId, publisher].join('|');

    useEffect(() => {
        let current = true;
        comicService.getSeriesList({ libraryId: library.id, sort: 'RecentlyAdded', descending: true, take: 24 }, serverId)
            .then(page => {
                if (!current) return;
                setSamples({ total: page.total, covers: page.items.flatMap(series => (series.coverUrl && !isDrawnCover(series.coverUrl) ? [series.coverUrl] : [])).slice(0, SAMPLE_COVERS) });
            })
            .catch(error => console.error('Failed to load the library covers', error));
        return () => { current = false; };
    }, [library.id, serverId, version]);

    useEffect(() => {
        if (tab === 'collections' || tab === 'favorites' || tab === 'for-you') return;
        let current = true;
        const load = async (): Promise<Shown> => {
            if (arcId) return { kind: 'issues', issues: await comicService.getAllIssues({ topicId: arcId }, serverId) };
            if (tab === 'series') return { kind: 'series', series: await comicService.getAllSeries(JSON.parse(queryKey) as ComicSeriesQuery, serverId) };
            const [tiles, credits] = await Promise.all([loadTiles(tab, library.id, serverId), loadCredits(tab, library.id, serverId)]);
            return { kind: 'tiles', tiles, credits };
        };
        const timer = window.setTimeout(() => {
            load()
                .then(shown => {
                    if (!current) return;
                    setLoaded({ place, shown });
                    setFailure(null);
                })
                .catch(error => { if (current) setFailure(errorDetail(error, LOAD_FAILED)); });
        }, wantedSearch ? 250 : 0);
        return () => {
            current = false;
            window.clearTimeout(timer);
        };
    }, [arcId, library.id, place, queryKey, serverId, tab, version, wantedSearch]);

    const chooseTab = (next: ComicTab) => {
        selection.stop();
        localStorage.setItem(tabKey, next);
        setLastTab(next);
        setSearch('');
        setParams(next === 'series' ? {} : { tab: next }, { replace: !narrowed });
    };
    const chooseView = (next: LibraryView<ComicSeriesSort>) => {
        setView(next);
        localStorage.setItem(viewKey, JSON.stringify(next));
    };
    const narrowTo = (by: Record<string, string>) => {
        selection.stop();
        setSearch('');
        setParams(by);
    };

    const saveAsPlaylist = async (issues: ComicIssueItem[]) => {
        setSavingPlaylist(true);
        try {
            const { id } = await playlistService.createPlaylistWithItems(params.get('name') ?? 'Story arc', 'Comics', issues.map(issue => issue.id), serverId);
            void navigate(`${serverId ? `/server/${serverId}` : ''}/playlist/${id}`);
        } catch (error) {
            setSavingPlaylist(false);
            await dialog.alert(errorDetail(error, "This story arc couldn't be saved as a playlist."));
        }
    };

    const shown = loaded?.place === place ? loaded.shown : null;
    const filtered = narrowed || view.status !== 'All' || wantedSearch !== '';

    return (
        <div className="min-h-full pb-20">
            <LibraryHero
                library={{ name: library.name, type: LIBRARY_TYPE_LABELS.Comic }}
                totalItems={samples.total}
                totalCollections={0}
                samplePosters={samples.covers}
                itemName="series"
                itemsName="series"
                actions={isAdmin && <BookLibraryMenu library={library} serverId={serverId} />}
            />

            <div className="px-8 pt-2 max-md:px-4">
                <Tabs<ComicTab>
                    tabs={tabs}
                    active={tab}
                    onChange={chooseTab}
                    actions={<HistoryButton label="Reading history" onClick={() => { void navigate(`${serverId ? `/server/${serverId}` : ''}/comic-history`); }} />}
                />
            </div>

            {tab === 'for-you' && (
                <div className="space-y-10 pt-8">
                    <LibraryReadingForYou libraryId={library.id} howToStart="Read or favorite a few comics" serverId={serverId} version={version} onChanged={reload} />
                </div>
            )}

            <div className={tab === 'for-you' ? 'hidden' : 'px-8 pt-6 max-md:px-4'}>
                {isAdmin && <UnreadableFiles libraryId={library.id} serverId={serverId} version={version} />}
                {isAdmin && <MisnamedFiles libraryId={library.id} serverId={serverId} version={version} />}
                {narrowed && (
                    <div className="mb-4 flex flex-wrap items-center gap-3">
                        <h2 className="m-0 text-2xl font-semibold" style={{ color: 'var(--vora-text-primary)' }}>{params.get('name') ?? 'Series'}</h2>
                        <Button type="button" size="xs" onClick={() => chooseTab('series')}>Show all series</Button>
                        {arcId && shown?.kind === 'issues' && shown.issues.length > 0 && (
                            <Button type="button" size="xs" disabled={savingPlaylist} onClick={() => { void saveAsPlaylist(shown.issues); }}>Save as playlist</Button>
                        )}
                        {personId && <FavoriteButton kind="people" id={personId} serverId={serverId} />}
                        {personId && isAdmin && <HeroMoreButton title={params.get('name') ?? 'Person'} entries={names.entriesFor({ kind: 'person', id: personId, name: params.get('name') ?? '' })} />}
                    </div>
                )}
                {tab === 'favorites' && favorites ? (
                    <FavoriteComics
                        libraryId={library.id}
                        favorites={favorites}
                        serverId={serverId}
                        version={version}
                        onChanged={reload}
                        peopleGrid={people => <TileGrid tab="creators" tiles={people.map(creatorTile)} serverId={serverId} onPick={narrowTo} onChanged={reload} />}
                    />
                ) : tab === 'collections' ? (
                    <LibraryCollections library={library} serverId={serverId} version={version} onChanged={reload} emptyText="Collections group comics with other comics, or with the films and shows made from them." />
                ) : failure ? (
                    <EmptyState title="Couldn't load this library" description={failure} action={<Button type="button" onClick={reload}>Try again</Button>} />
                ) : !shown ? (
                    <MediaGrid size="sm">
                        {Array.from({ length: 18 }, (_, index) => <div key={index} className="vora-skeleton aspect-[2/3]" aria-hidden="true" />)}
                    </MediaGrid>
                ) : shown.kind === 'tiles' ? (
                    <>
                        <TileGrid key={tab} tab={tab} tiles={shown.tiles} serverId={serverId} onPick={narrowTo} onChanged={reload} />
                        <CatalogCredits credits={shown.credits} className="mt-6" />
                    </>
                ) : shown.kind === 'issues' ? (
                    shown.issues.length > 0
                        ? <ComicIssueGrid issues={shown.issues} serverId={serverId} onChanged={reload} namesSeries />
                        : <EmptyState title="No issues in this story arc" />
                ) : (
                    <>
                        {selection.isOn ? (
                            <SelectionBar kind="comicSeries" titles={shown.series} libraryId={library.id} selection={selection} whileHeld={whileHeld} serverId={serverId} />
                        ) : (shown.series.length > 0 || filtered) && (
                            <BookToolbar sorts={SORTS} startsDescending={startsDescending} noun="series" nouns="series" view={view} onChange={chooseView} search={search} onSearch={setSearch} count={shown.series.length} isAdmin={isAdmin} onSelect={selection.start} />
                        )}
                        {shown.series.length > 0 ? (
                            <ComicSeriesGrid series={shown.series} serverId={serverId} onChanged={reload} selection={selection} />
                        ) : filtered ? (
                            <EmptyState title="No series match" description="Try another search or filter." />
                        ) : (
                            <EmptyState
                                title="This library is empty"
                                description={isAdmin ? 'Run a scan from the menu to import comics from the configured folders.' : 'Ask your server admin to scan in some comics.'}
                            />
                        )}
                    </>
                )}
            </div>
            {names.dialogs}
        </div>
    );
}

function TileGrid({ tab, tiles, serverId, onPick, onChanged }: { tab: ComicTab; tiles: Tile[]; serverId?: string; onPick: (by: Record<string, string>) => void; onChanged: () => void }) {
    const drawn = useCardsInSteps(tiles.length, 80);
    const { favorites, menuFor } = useFavorites(serverId);
    const { openMenu, menu } = useOpenedMenu();
    const names = useNameActions({ serverId, onChanged });
    if (tiles.length === 0) {
        const name = TABS.find(each => each.key === tab)?.label.toLowerCase();
        return <EmptyState title={`No ${name} yet`} description="They are read from the comics' files and from the metadata plugins." />;
    }
    return (
        <>
            <MediaGrid size="sm">
                {tiles.slice(0, drawn).map(tile => (
                    <MediaCard
                        key={tile.id}
                        title={tile.title}
                        captionLines={[tile.line]}
                        imageUrl={tile.imageUrl}
                        shape={tab === 'creators' ? 'circle' : 'poster'}
                        fill
                        navId={tile.id}
                        onClick={() => onPick(tile.narrowsTo)}
                        onMenu={tab === 'creators' && (favorites || isServerAdmin()) ? at => openMenu(tile.title, tidyMenu([...menuFor('people', tile.id), ...names.entriesFor({ kind: 'person', id: tile.id, name: tile.title })]), at) : undefined}
                    />
                ))}
            </MediaGrid>
            {menu}
            {names.dialogs}
        </>
    );
}
