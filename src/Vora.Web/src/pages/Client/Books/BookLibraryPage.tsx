import { useCallback, useEffect, useState } from 'react';
import { useNavigate, useSearchParams } from 'react-router-dom';
import { bookService, type BookListItem, type BookPerson, type BookQuery, type BookSeries } from '../../../api/Books/bookService';
import type { MediaLibrary } from '../../../api/Media/libraryService';
import BookLibraryMenu from '../../../components/Books/BookLibraryMenu';
import BookGrid from '../../../components/Books/BookGrid';
import { BookPeopleGrid, BookSeriesGrid, FavoriteButton } from '../../../components/Books/BookGroupGrids';
import FavoriteBooks from '../../../components/Books/FavoriteBooks';
import { LibraryReadingForYou } from '../../../components/Media/ReadingForYou';
import UnreadableFiles from '../../../components/Books/UnreadableFiles';
import BookPersonHeader from '../../../components/Books/BookPersonHeader';
import { useNameActions } from '../../../components/Books/Editing/useNameActions';
import HistoryButton from '../../../components/Books/HistoryButton';
import BookToolbar from '../../../components/Books/BookToolbar';
import SelectionBar from '../../../components/Books/Selecting/SelectionBar';
import { useHeldReload, useSelection } from '../../../components/Books/Selecting/useSelection';
import { readBookView, sortsFor, startsDescending, statusQuery, type BookView } from '../../../components/Books/bookView';
import LibraryCollections from '../../../components/Collections/LibraryCollections';
import LibraryHero from '../../../components/Client/LibraryHero';
import Button from '../../../components/Client/Primitives/Button';
import EmptyState from '../../../components/Client/Primitives/EmptyState';
import MediaGrid from '../../../components/Client/Primitives/MediaGrid';
import Tabs from '../../../components/Client/Primitives/Tabs';
import { useBookActions } from '../../../components/Books/useBookActions';
import { HeroMoreButton } from '../../../components/Client/Primitives/DetailHero';
import { useFavorites } from '../../../hooks/useFavorites';
import { useFeatureFlags } from '../../../hooks/useFeatureFlags';
import { useSignalREvent } from '../../../hooks/useSignalREvent';
import { LIBRARY_TYPE_LABELS } from '../../../utils/libraryTypes';
import { isServerAdmin } from '../../../utils/isServerAdmin';
import { errorDetail } from '../../../utils/apiError';
import { isDrawnCover } from '../../../utils/thumbnails';

type BookTab = 'books' | 'series' | 'authors' | 'narrators' | 'collections' | 'favorites' | 'for-you';
const TABS: readonly { key: BookTab; label: string }[] = [
    { key: 'books', label: 'Books' },
    { key: 'series', label: 'Series' },
    { key: 'authors', label: 'Authors' },
    { key: 'narrators', label: 'Narrators' },
    { key: 'collections', label: 'Collections' },
    { key: 'favorites', label: 'Favorites' },
    { key: 'for-you', label: 'For You' },
];
const LOADS_ITSELF: readonly BookTab[] = ['collections', 'favorites', 'for-you'];
const LOAD_FAILED = "The server couldn't load this library";
const SAMPLE_COVERS = 6;

interface Picked {
    books: BookListItem[];
    query: string;
}

export default function BookLibraryPage({ library, serverId }: { library: MediaLibrary; serverId?: string }) {
    const navigate = useNavigate();
    const format = library.type === 'EBook' ? 'EBook' : 'Audiobook';
    const { favorites } = useFavorites(serverId);
    const flags = useFeatureFlags();
    const tabs = TABS.filter(tab => (tab.key !== 'narrators' || format !== 'EBook') && (tab.key !== 'favorites' || favorites) && (tab.key !== 'for-you' || flags.forYou));
    const [params, setParams] = useSearchParams();
    const tabKey = `vora_library_tab_${library.id}`;
    const viewKey = `vora_library_filter_${library.id}`;
    const seriesId = params.get('series') ?? undefined;
    const personId = params.get('person') ?? undefined;
    const narrowed = seriesId !== undefined || personId !== undefined;
    const [lastTab, setLastTab] = useState(() => localStorage.getItem(tabKey));
    const savedTab = tabs.find(tab => tab.key === (params.get('tab') ?? lastTab))?.key;
    const tab: BookTab = narrowed ? 'books' : savedTab ?? 'books';

    const isAdmin = isServerAdmin();
    const [view, setView] = useState<BookView>(() => readBookView(localStorage.getItem(viewKey), isAdmin));
    const selection = useSelection();
    const [search, setSearch] = useState('');
    const wantedSearch = search.trim();
    const [picked, setPicked] = useState<Picked | null>(null);
    const [samples, setSamples] = useState<{ total: number; covers: string[] }>({ total: 0, covers: [] });
    const [series, setSeries] = useState<BookSeries[] | null>(null);
    const [people, setPeople] = useState<{ tab: BookTab; people: BookPerson[] } | null>(null);
    const [failure, setFailure] = useState<string | null>(null);
    const [version, setVersion] = useState(0);

    const { reload, whileHeld } = useHeldReload(useCallback(() => setVersion(count => count + 1), []));
    useSignalREvent('LibraryUpdated', useCallback((id: string) => {
        if (id.toLowerCase() === library.id.toLowerCase()) reload();
    }, [library.id, reload]));
    const { seriesMarks } = useBookActions(serverId, reload);
    const names = useNameActions({
        serverId,
        onChanged: renamed => {
            if (renamed) setParams(known => ({ ...Object.fromEntries(known), name: renamed }), { replace: true });
            reload();
        },
    });
    useSignalREvent('ReadingStateChanged', reload);

    const query: BookQuery = {
        libraryId: library.id,
        seriesId,
        personId,
        search: wantedSearch || undefined,
        ...statusQuery(view.status),
        sort: seriesId ? 'Series' : view.sort,
        descending: seriesId ? false : view.descending,
    };
    const queryKey = JSON.stringify(query);

    useEffect(() => {
        let current = true;
        bookService.getBooks({ libraryId: library.id, sort: 'RecentlyAdded', take: 24 }, serverId)
            .then(page => {
                if (!current) return;
                setSamples({
                    total: page.total,
                    covers: page.items.flatMap(book => (book.coverUrl && !isDrawnCover(book.coverUrl) ? [book.coverUrl] : [])).slice(0, SAMPLE_COVERS),
                });
            })
            .catch(error => console.error('Failed to load the library covers', error));
        return () => { current = false; };
    }, [library.id, serverId, version]);

    useEffect(() => {
        if (tab !== 'books') return;
        let current = true;
        const timer = window.setTimeout(() => {
            bookService.getAllBooks(JSON.parse(queryKey) as BookQuery, serverId)
                .then(page => {
                    if (!current) return;
                    setPicked({ books: page.items, query: queryKey });
                    setFailure(null);
                })
                .catch(error => { if (current) setFailure(errorDetail(error, LOAD_FAILED)); });
        }, wantedSearch ? 250 : 0);
        return () => {
            current = false;
            window.clearTimeout(timer);
        };
    }, [tab, queryKey, wantedSearch, serverId, version]);

    useEffect(() => {
        if (tab === 'books' || LOADS_ITSELF.includes(tab)) return;
        let current = true;
        const load = tab === 'series'
            ? bookService.getSeries(library.id, serverId).then(found => { if (current) setSeries(found); })
            : bookService.getPeople(library.id, tab === 'authors' ? 'Author' : 'Narrator', serverId).then(found => { if (current) setPeople({ tab, people: found }); });
        load
            .then(() => { if (current) setFailure(null); })
            .catch(error => { if (current) setFailure(errorDetail(error, LOAD_FAILED)); });
        return () => { current = false; };
    }, [tab, library.id, serverId, version]);

    const chooseTab = (next: BookTab) => {
        selection.stop();
        localStorage.setItem(tabKey, next);
        setLastTab(next);
        setSearch('');
        setParams(next === 'books' ? {} : { tab: next }, { replace: !narrowed });
    };
    const chooseView = (next: BookView) => {
        setView(next);
        localStorage.setItem(viewKey, JSON.stringify(next));
    };
    const narrowTo = (key: 'series' | 'person', id: string, name: string) => {
        selection.stop();
        setSearch('');
        setParams({ [key]: id, name });
    };
    const openSeries = (id: string, name: string) => narrowTo('series', id, name);
    const openPerson = (id: string, name: string) => narrowTo('person', id, name);

    const historyLabel = format === 'EBook' ? 'Reading history' : 'Listening history';
    const historyPath = format === 'EBook' ? '/reading-history' : '/listening-history';
    const openHistory = () => navigate(serverId ? `/server/${serverId}${historyPath}` : historyPath);

    const shownPeople = people?.tab === tab ? people.people : null;
    const loading = LOADS_ITSELF.includes(tab) ? false : tab === 'books' ? picked === null : tab === 'series' ? series === null : shownPeople === null;
    const filtered = narrowed || view.status !== 'All' || wantedSearch !== '';

    return (
        <div className="min-h-full pb-20">
            <LibraryHero
                library={{ name: library.name, type: LIBRARY_TYPE_LABELS[format] }}
                totalItems={samples.total}
                totalCollections={0}
                samplePosters={samples.covers}
                itemName="book"
                actions={isAdmin && <BookLibraryMenu library={library} serverId={serverId} />}
            />

            <div className="px-8 pt-2 max-md:px-4">
                <Tabs<BookTab>
                    tabs={[...tabs]}
                    active={tab}
                    onChange={chooseTab}
                    actions={
                        <HistoryButton label={historyLabel} onClick={openHistory} />
                    }
                />
            </div>

            {tab === 'for-you' && (
                <div className="space-y-10 pt-8">
                    <LibraryReadingForYou libraryId={library.id} howToStart={`${format === 'Audiobook' ? 'Listen to' : 'Read'}, rate or favorite a few books`} serverId={serverId} version={version} onChanged={reload} />
                </div>
            )}

            <div className={tab === 'for-you' ? 'hidden' : 'px-8 pt-6 max-md:px-4'}>
                {isAdmin && format === 'EBook' && <UnreadableFiles libraryId={library.id} serverId={serverId} version={version} />}
                {failure ? (
                    <EmptyState title="Couldn't load this library" description={failure} action={<Button type="button" onClick={reload}>Try again</Button>} />
                ) : loading ? (
                    <MediaGrid size="sm">
                        {Array.from({ length: 18 }, (_, index) => <div key={index} className={`vora-skeleton ${format === 'EBook' ? 'aspect-[2/3]' : 'aspect-square'}`} aria-hidden="true" />)}
                    </MediaGrid>
                ) : tab === 'books' && picked ? (
                    <>
                        {narrowed && (
                            <div className="mb-4 flex flex-wrap items-center gap-3">
                                <h2 className="m-0 text-2xl font-semibold" style={{ color: 'var(--vora-text-primary)' }}>{params.get('name') ?? 'Books'}</h2>
                                <Button type="button" size="xs" onClick={() => chooseTab('books')}>Show all books</Button>
                                {seriesId && <FavoriteButton kind="series" id={seriesId} serverId={serverId} />}
                                {seriesId && <HeroMoreButton title={params.get('name') ?? 'Series'} entries={[...seriesMarks(seriesId, format, params.get('name') ?? 'Series'), ...names.entriesFor({ kind: 'bookSeries', id: seriesId, name: params.get('name') ?? 'Series' })]} />}
                                {personId && <FavoriteButton kind="people" id={personId} serverId={serverId} />}
                                {personId && isAdmin && <HeroMoreButton title={params.get('name') ?? 'Person'} entries={names.entriesFor({ kind: 'person', id: personId, name: params.get('name') ?? '' })} />}
                            </div>
                        )}
                        {personId && <BookPersonHeader key={`${personId}-${version}`} personId={personId} serverId={serverId} />}
                        {selection.isOn ? (
                            <SelectionBar kind="book" titles={picked.books} libraryId={library.id} selection={selection} whileHeld={whileHeld} serverId={serverId} />
                        ) : (picked.books.length > 0 || filtered) && (
                            <BookToolbar sorts={sortsFor(format)} startsDescending={startsDescending} noun="book" view={view} onChange={chooseView} search={search} onSearch={setSearch} count={picked.books.length} isAdmin={isAdmin} onSelect={selection.start} />
                        )}
                        {picked.books.length > 0 ? (
                            <BookGrid books={picked.books} serverId={serverId} onChanged={reload} showSeriesPosition={seriesId !== undefined} selection={selection} />
                        ) : filtered ? (
                            <EmptyState title="No books match" description="Try another search or filter." />
                        ) : (
                            <EmptyState
                                title="This library is empty"
                                description={isAdmin ? 'Run a scan from the menu to import books from the configured folders.' : 'Ask your server admin to scan in some books.'}
                            />
                        )}
                    </>
                ) : tab === 'favorites' && favorites ? (
                    <FavoriteBooks libraryId={library.id} format={format} favorites={favorites} serverId={serverId} version={version} onChanged={reload} onOpenSeries={openSeries} onOpenPerson={openPerson} />
                ) : tab === 'collections' ? (
                    <LibraryCollections library={library} serverId={serverId} version={version} onChanged={reload} emptyText="Collections group books with other books, or with the films and shows made from them." />
                ) : tab === 'series' && series ? (
                    series.length === 0 ? <EmptyState title="No series yet" description="Books that belong to a series are grouped here." /> : (
                        <BookSeriesGrid series={series} format={format} serverId={serverId} onOpen={openSeries} onChanged={reload} />
                    )
                ) : shownPeople && shownPeople.length > 0 ? (
                    <BookPeopleGrid people={shownPeople} serverId={serverId} onOpen={openPerson} onChanged={reload} />
                ) : (
                    <EmptyState title={tab === 'authors' ? 'No authors yet' : 'No narrators yet'} description="They are read from the books' files and folders." />
                )}
            </div>
            {names.dialogs}
        </div>
    );
}
