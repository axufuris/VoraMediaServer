import { useCallback, useEffect, useState } from 'react';
import { useNavigate, useSearchParams } from 'react-router-dom';
import { bookService, type BookListItem, type BookPerson, type BookQuery, type BookSeries } from '../../../api/Books/bookService';
import { libraryAdminService } from '../../../api/Media/libraryAdminService';
import type { MediaLibrary } from '../../../api/Media/libraryService';
import BookGrid from '../../../components/Books/BookGrid';
import UnreadableFiles from '../../../components/Books/UnreadableFiles';
import BookPersonHeader from '../../../components/Books/BookPersonHeader';
import BookToolbar from '../../../components/Books/BookToolbar';
import { readBookView, type BookView } from '../../../components/Books/bookView';
import LibraryHero from '../../../components/Client/LibraryHero';
import Button from '../../../components/Client/Primitives/Button';
import EmptyState from '../../../components/Client/Primitives/EmptyState';
import IconButton from '../../../components/Client/Primitives/IconButton';
import MediaCard from '../../../components/Client/Primitives/MediaCard';
import MediaGrid from '../../../components/Client/Primitives/MediaGrid';
import MenuItem from '../../../components/Client/Primitives/MenuItem';
import Tabs from '../../../components/Client/Primitives/Tabs';
import { useDialog } from '../../../dialogs';
import { useSignalREvent } from '../../../hooks/useSignalREvent';
import { coverShape } from '../../../utils/bookProgress';
import { LIBRARY_TYPE_LABELS } from '../../../utils/libraryTypes';
import { StorageKeys } from '../../../utils/storageKeys';
import { errorDetail } from '../../../utils/apiError';

type BookTab = 'books' | 'series' | 'authors' | 'narrators';
const TABS: readonly { key: BookTab; label: string }[] = [
    { key: 'books', label: 'Books' },
    { key: 'series', label: 'Series' },
    { key: 'authors', label: 'Authors' },
    { key: 'narrators', label: 'Narrators' },
];
const LOAD_FAILED = "The server couldn't load this library";
const SAMPLE_COVERS = 6;

const bookCount = (books: number) => `${books.toLocaleString()} ${books === 1 ? 'book' : 'books'}`;

interface Picked {
    books: BookListItem[];
    query: string;
}

export default function BookLibraryPage({ library, serverId }: { library: MediaLibrary; serverId?: string }) {
    const navigate = useNavigate();
    const format = library.type === 'EBook' ? 'EBook' : 'Audiobook';
    const tabs = format === 'EBook' ? TABS.filter(tab => tab.key !== 'narrators') : TABS;
    const [params, setParams] = useSearchParams();
    const tabKey = `vora_library_tab_${library.id}`;
    const viewKey = `vora_library_filter_${library.id}`;
    const seriesId = params.get('series') ?? undefined;
    const personId = params.get('person') ?? undefined;
    const narrowed = seriesId !== undefined || personId !== undefined;
    const [lastTab, setLastTab] = useState(() => localStorage.getItem(tabKey));
    const savedTab = tabs.find(tab => tab.key === (params.get('tab') ?? lastTab))?.key;
    const tab: BookTab = narrowed ? 'books' : savedTab ?? 'books';

    const [view, setView] = useState<BookView>(() => readBookView(localStorage.getItem(viewKey)));
    const [search, setSearch] = useState('');
    const wantedSearch = search.trim();
    const [picked, setPicked] = useState<Picked | null>(null);
    const [samples, setSamples] = useState<{ total: number; covers: string[] }>({ total: 0, covers: [] });
    const [series, setSeries] = useState<BookSeries[] | null>(null);
    const [people, setPeople] = useState<{ tab: BookTab; people: BookPerson[] } | null>(null);
    const [failure, setFailure] = useState<string | null>(null);
    const [version, setVersion] = useState(0);

    const reload = useCallback(() => setVersion(count => count + 1), []);
    useSignalREvent('LibraryUpdated', useCallback((id: string) => {
        if (id.toLowerCase() === library.id.toLowerCase()) reload();
    }, [library.id, reload]));
    useSignalREvent('ReadingStateChanged', reload);

    const query: BookQuery = {
        libraryId: library.id,
        seriesId,
        personId,
        search: wantedSearch || undefined,
        status: view.status === 'All' ? undefined : view.status,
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
                    covers: page.items.flatMap(book => (book.coverUrl ? [book.coverUrl] : [])).slice(0, SAMPLE_COVERS),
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
        if (tab === 'books') return;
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
        setSearch('');
        setParams({ [key]: id, name });
    };

    const historyLabel = format === 'EBook' ? 'Reading history' : 'Listening history';
    const historyPath = format === 'EBook' ? '/reading-history' : '/listening-history';
    const openHistory = () => navigate(serverId ? `/server/${serverId}${historyPath}` : historyPath);

    const isAdmin = localStorage.getItem(StorageKeys.isServerAdmin) === 'true';
    const shownPeople = people?.tab === tab ? people.people : null;
    const loading = tab === 'books' ? picked === null : tab === 'series' ? series === null : shownPeople === null;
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
                        <>
                            <Button type="button" size="sm" className="max-md:hidden" onClick={openHistory}>{historyLabel}</Button>
                            <IconButton type="button" shape="square" surface="raised" className="h-10 w-10 md:hidden" aria-label={historyLabel} onClick={openHistory}>
                                <svg aria-hidden="true" width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round"><path d="M3 12a9 9 0 1 0 3-6.7L3 8" /><path d="M3 3v5h5" /><path d="M12 7v5l3 2" /></svg>
                            </IconButton>
                        </>
                    }
                />
            </div>

            <div className="px-8 pt-6 max-md:px-4">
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
                            </div>
                        )}
                        {personId && <BookPersonHeader key={personId} personId={personId} serverId={serverId} />}
                        {(picked.books.length > 0 || filtered) && (
                            <BookToolbar format={format} view={view} onChange={chooseView} search={search} onSearch={setSearch} count={picked.books.length} />
                        )}
                        {picked.books.length > 0 ? (
                            <BookGrid books={picked.books} serverId={serverId} onChanged={reload} showSeriesPosition={seriesId !== undefined} />
                        ) : filtered ? (
                            <EmptyState title="No books match" description="Try another search or filter." />
                        ) : (
                            <EmptyState
                                title="This library is empty"
                                description={isAdmin ? 'Run a scan from the menu to import books from the configured folders.' : 'Ask your server admin to scan in some books.'}
                            />
                        )}
                    </>
                ) : tab === 'series' && series ? (
                    series.length === 0 ? <EmptyState title="No series yet" description="Books that belong to a series are grouped here." /> : (
                        <MediaGrid size="sm">
                            {series.map(entry => (
                                <MediaCard
                                    key={entry.id}
                                    title={entry.name}
                                    captionLines={[bookCount(entry.books)]}
                                    imageUrl={entry.coverUrl}
                                    shape={coverShape(format)}
                                    fill
                                    navId={entry.id}
                                    onClick={() => narrowTo('series', entry.id, entry.name)}
                                />
                            ))}
                        </MediaGrid>
                    )
                ) : shownPeople && shownPeople.length > 0 ? (
                    <MediaGrid size="sm">
                        {shownPeople.map(person => (
                            <MediaCard
                                key={person.id}
                                title={person.name}
                                captionLines={[bookCount(person.books)]}
                                imageUrl={person.imageUrl}
                                shape="circle"
                                fill
                                navId={person.id}
                                onClick={() => narrowTo('person', person.id, person.name)}
                            />
                        ))}
                    </MediaGrid>
                ) : (
                    <EmptyState title={tab === 'authors' ? 'No authors yet' : 'No narrators yet'} description="They are read from the books' files and folders." />
                )}
            </div>
        </div>
    );
}

function BookLibraryMenu({ library, serverId }: { library: MediaLibrary; serverId?: string }) {
    const dialog = useDialog();
    const navigate = useNavigate();
    const [open, setOpen] = useState(false);

    const run = async (request: () => Promise<void>, failed: string) => {
        setOpen(false);
        try {
            await request();
        } catch (error) {
            console.error(failed, error);
            await dialog.alert({ title: failed, message: errorDetail(error, 'Please try again'), tone: 'danger' });
        }
    };

    const remove = async () => {
        setOpen(false);
        const confirmed = await dialog.confirm({
            title: 'Delete library?',
            message: 'This will remove all associated media records from Vora. Your physical files on disk will NOT be touched.',
            confirmText: 'Delete',
            tone: 'danger',
        });
        if (!confirmed) return;
        await run(async () => {
            await libraryAdminService.deleteLibrary(library.id, serverId);
            navigate('/');
        }, 'Could not delete the library');
    };

    return (
        <div className="relative inline-block">
            <IconButton shape="square" surface="raised" type="button" onClick={() => setOpen(shown => !shown)} aria-label="Library actions" aria-expanded={open} className="h-10 w-10">
                <svg aria-hidden="true" width="18" height="18" viewBox="0 0 24 24" fill="currentColor"><path d="M12 8c1.1 0 2-.9 2-2s-.9-2-2-2-2 .9-2 2 .9 2 2 2zm0 2c-1.1 0-2 .9-2 2s.9 2 2 2 2-.9 2-2-.9-2-2-2zm0 6c-1.1 0-2 .9-2 2s.9 2 2 2 2-.9 2-2-.9-2-2-2z" /></svg>
            </IconButton>
            {open && (
                <>
                    <div className="fixed inset-0 z-[150]" onClick={() => setOpen(false)} />
                    <div className="vora-panel absolute right-0 z-[200] mt-2 w-56 overflow-hidden rounded-xl">
                        <div className="py-1">
                            <MenuItem type="button" onClick={() => navigate(`/admin/libraries/${library.id}/manage`)}>Edit</MenuItem>
                            <MenuItem type="button" onClick={() => { void run(async () => { await libraryAdminService.triggerScan(library.id, serverId); }, 'Could not start the scan'); }}>Scan library files</MenuItem>
                            <div className="border-t" style={{ borderColor: 'var(--vora-border-subtle)' }} />
                            <MenuItem tone="danger" type="button" className="font-medium" onClick={() => { void remove(); }}>Delete library</MenuItem>
                        </div>
                    </div>
                </>
            )}
        </div>
    );
}
