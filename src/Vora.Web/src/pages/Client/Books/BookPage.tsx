import { useCallback, useEffect, useRef, useState } from 'react';
import { useNavigate, useParams } from 'react-router-dom';
import { bookService, type BookDetails, type BookListItem } from '../../../api/Books/bookService';
import { readAlongService } from '../../../api/Books/readAlongService';
import BookMatchModal from '../../../components/Books/BookMatchModal';
import BookmarkList from '../../../components/Books/BookmarkList';
import BookRow from '../../../components/Books/BookRow';
import CatalogCredits from '../../../components/Books/CatalogCredits';
import ChapterList from '../../../components/Books/ChapterList';
import { placeElsewhere, placeQuestion, readableAlong } from '../../../components/Books/placeElsewhere';
import BookDownloadDialog from '../../../components/Books/BookDownloadDialog';
import LinkEditionDialog from '../../../components/Books/LinkEditionDialog';
import { bookDownloadService } from '../../../api/Books/bookDownloadService';
import ReadAlongNotes from '../../../components/Books/ReadAlongNotes';
import BookUpNextCard from '../../../components/Books/BookUpNextCard';
import { HIDDEN_OVERVIEW, hiddenCoverIcon } from '../../../components/Books/spoilers';
import { useBookUpNext } from '../../../components/Books/useBookUpNext';
import { useBookActions } from '../../../components/Books/useBookActions';
import { onSavedPlace } from '../../../components/Books/savedPlace';
import { useBookmarks } from '../../../components/Books/useBookmarks';
import { useWantedBook } from '../../../components/Books/useWantedBook';
import { wantedLabel } from '../../../components/Books/wantedBook';
import { BookmarkIcon } from '../../../components/Client/Primitives/ActionIcons';
import EditReadingDetailsModal from '../../../components/Books/Editing/EditReadingDetailsModal';
import Button from '../../../components/Client/Primitives/Button';
import DetailHero, { HeroChip, HeroCredits, HeroIconButton, HeroMoreButton, HeroProgress } from '../../../components/Client/Primitives/DetailHero';
import EmptyState from '../../../components/Client/Primitives/EmptyState';
import MediaCard from '../../../components/Client/Primitives/MediaCard';
import MediaRow, { MediaRowItem } from '../../../components/Client/Primitives/MediaRow';
import { logPath } from '../../../components/Admin/logLinks';
import { menuAction, menuSeparator } from '../../../components/Client/Primitives/menuEntries';
import HeroFavorite from '../../../components/Favorites/HeroFavorite';
import HeroRate from '../../../components/Media/HeroRate';
import ViewerRatings from '../../../components/Media/ViewerRatings';
import SectionHeader from '../../../components/Client/Primitives/SectionHeader';
import { useDialog } from '../../../dialogs';
import { useSignalREvent } from '../../../hooks/useSignalREvent';
import { errorDetail, isMissingOrForbidden } from '../../../utils/apiError';
import { chapterAt, coverShape, formatLength, hasStarted, isEbook, startLabel, timeLeftLabel } from '../../../utils/bookProgress';
import { renderNavIcon } from '../../../layouts/parts/navIcons';
import { isOffline } from '../../../offline/offlineMode';
import { serverVault } from '../../../utils/serverVault';
import { StorageKeys } from '../../../utils/storageKeys';

const CHAPTERS_SHOWN = 12;

export default function BookPage() {
    const { serverId, id } = useParams<{ serverId?: string; id: string }>();
    const [book, setBook] = useState<BookDetails | null>(null);
    const [failure, setFailure] = useState<{ missing: boolean; message: string } | null>(null);
    const [version, setVersion] = useState(0);
    const loaded = useRef(false);
    const reload = useCallback(() => setVersion(count => count + 1), []);

    useSignalREvent('ReadingStateChanged', useCallback((bookId: string) => {
        if (bookId.toLowerCase() === id?.toLowerCase()) reload();
    }, [id, reload]));

    useEffect(() => onSavedPlace(({ state, serverId: savedOn }) => {
        if (state.bookId !== id || savedOn !== (serverId ?? serverVault.getActiveServer()?.id)) return;
        if (!loaded.current) reload();
        setBook(shown => shown && { ...shown, positionSeconds: state.positionSeconds, progress: state.progress, isFinished: state.isFinished, state });
    }), [id, reload, serverId]);

    useEffect(() => {
        if (!id) return;
        let current = true;
        bookService.getBook(id, serverId)
            .then(found => {
                if (!current) return;
                loaded.current = true;
                setBook(found);
                setFailure(null);
            })
            .catch(error => {
                if (current) setFailure({ missing: isMissingOrForbidden(error), message: errorDetail(error, "The server couldn't load this book") });
            });
        return () => { current = false; };
    }, [id, serverId, version]);

    if (failure && book?.id !== id) {
        return failure.missing
            ? <EmptyState title="Book not found" description="The book you tried to open doesn't exist or you don't have access to it." />
            : <EmptyState title="Couldn't load this book" description={failure.message} action={<Button type="button" onClick={reload}>Try again</Button>} />;
    }
    if (!book || book.id !== id) return <div className="vora-skeleton h-[28rem] w-full" role="status" aria-label="Loading" />;
    return <LoadedBook key={book.id} book={book} serverId={serverId} onChanged={reload} />;
}

function LoadedBook({ book, serverId, onChanged }: { book: BookDetails; serverId?: string; onChanged: () => void }) {
    const offline = isOffline();
    const navigate = useNavigate();
    const actions = useBookActions(serverId, onChanged);
    const { isWanted, toggle: toggleWanted } = useWantedBook(offline ? null : book, serverId);
    const bookmarks = useBookmarks(book.id, serverId);
    const upNext = useBookUpNext(book.id, serverId, book.isFinished && !offline);
    const [linking, setLinking] = useState(false);
    const [downloading, setDownloading] = useState(false);
    const [matching, setMatching] = useState(false);
    const dialog = useDialog();
    const isAdmin = !offline && localStorage.getItem(StorageKeys.isServerAdmin) === 'true';
    const [allChapters, setAllChapters] = useState(false);
    const [editing, setEditing] = useState(false);
    const [inSeries, setInSeries] = useState<BookListItem[]>([]);

    const { seriesId, libraryId } = book;
    useEffect(() => {
        if (!seriesId || offline) return;
        let current = true;
        bookService.getBooks({ libraryId, seriesId, sort: 'Series' }, serverId)
            .then(page => { if (current) setInSeries(page.items); })
            .catch(error => console.error('Failed to load the series', error));
        return () => { current = false; };
    }, [libraryId, offline, seriesId, serverId, book.isFinished]);

    const libraryPath = `${serverId ? `/server/${serverId}` : ''}/library/${libraryId}`;
    const openPerson = (person: { id: string; name: string }) => navigate(`${libraryPath}?${new URLSearchParams({ person: person.id, name: person.name })}`);
    const openSeries = () => {
        if (seriesId) navigate(`${libraryPath}?${new URLSearchParams({ series: seriesId, name: book.seriesName ?? '' })}`);
    };

    const refreshDetails = async () => {
        try {
            await bookService.refreshDetails(book.id, serverId);
            onChanged();
        } catch (error) {
            await dialog.alert({ title: 'Nothing was changed', message: errorDetail(error, 'Please try again') });
        }
    };
    const unlink = async () => {
        try {
            await readAlongService.unlink(book.id, serverId);
            onChanged();
        } catch (error) {
            await dialog.alert({ title: "Couldn't unlink this book", message: errorDetail(error, 'Try again in a moment.'), tone: 'danger' });
        }
    };
    const menuEntries = () => [
        ...actions.menuFor(book, { onBookPage: true }),
        ...(!offline && isEbook(book) && !book.isProtected && bookDownloadService.isAllowed(serverId) ? [menuAction('save-file', 'Save file', () => setDownloading(true))] : []),
        ...(isAdmin ? [
            menuSeparator('admin'),
            menuAction('edit-details', 'Edit details', () => setEditing(true)),
            menuAction('fix-match', 'Fix match', () => setMatching(true)),
            menuAction('refresh-details', 'Refresh details', () => { void refreshDetails(); }),
            menuAction('view-log', 'View log', () => { void navigate(logPath({ itemId: book.id, item: book.title }, serverId)); }),
            menuAction('link', isEbook(book) ? 'Link an audiobook' : 'Link an e-book', () => setLinking(true)),
            ...(book.otherEditions.length > 0 ? [menuAction('unlink', 'Unlink from other editions', () => { void unlink(); })] : []),
        ] : []),
    ];

    const reads = isEbook(book);
    const alongside = book.isProtected ? undefined : readableAlong(book).find(edition => edition.format !== book.format);
    const readAlong = (other: string) => {
        const [ebookId, audiobookId] = reads ? [book.id, other] : [other, book.id];
        void navigate(`${serverId ? `/server/${serverId}` : ''}/read/${ebookId}`, { state: { readAlong: audiobookId } });
    };
    const begin = async () => {
        const elsewhere = reads || offline ? null : await placeElsewhere(book, serverId);
        if (elsewhere && await dialog.confirm(placeQuestion(book, elsewhere))) actions.listen(book, elsewhere.positionSeconds);
        else actions.start(book);
    };
    const started = hasStarted(book);
    const currentChapter = started ? chapterAt(book.chapters, book.positionSeconds) : undefined;
    const shownChapters = allChapters ? book.chapters : book.chapters.slice(0, CHAPTERS_SHOWN);
    const others = inSeries.filter(other => other.id !== book.id);
    const authors = book.people.filter(person => person.isAuthor);
    const narrators = book.people.filter(person => person.isNarrator);
    const seriesLine = book.seriesName && (book.seriesPosition != null ? `${book.seriesName}, book ${book.seriesPosition}` : book.seriesName);
    const peopleLine = (people: BookDetails['people']) => people.length > 0
        && (offline ? people.map(({ name }) => name).join(', ') : <PeopleLinks people={people} onOpen={openPerson} />);

    return (
        <div className="min-h-full pb-20">
            <DetailHero
                backdropSrc={book.coverUrl}
                softBackdrop
                transitionKey={book.id}
                posterSrc={book.coverUrl}
                posterPlaceholderIcon={book.hidesSpoilers ? hiddenCoverIcon : undefined}
                posterShape={coverShape(book.format)}
                eyebrow={offline ? seriesLine : book.seriesName && (
                    <Button type="button" variant="link" size="sm" className="-ml-1.5" onClick={openSeries}>
                        {seriesLine}
                    </Button>
                )}
                title={book.title}
                subtitle={book.subtitle}
                chips={
                    <>
                        {reads
                            ? book.fileFormats?.map(format => <HeroChip key={format}>{format.toUpperCase()}</HeroChip>)
                            : <HeroChip>{formatLength(book.lengthSeconds)}</HeroChip>}
                        {book.year != null && <HeroChip>{book.year}</HeroChip>}
                        {book.ageRating && <HeroChip>{book.ageRating}</HeroChip>}
                        {book.rating != null && <HeroChip>{`★ ${book.rating.toFixed(1)}${book.ratingSource ? ` ${book.ratingSource}` : ''}`}</HeroChip>}
                        {book.isAbridged && <HeroChip>Abridged</HeroChip>}
                        {book.isFinished && <HeroChip tone="accent">Finished</HeroChip>}
                    </>
                }
                ratings={!offline && <ViewerRatings myRating={book.myRating} serverAdminRating={book.serverAdminRating} isAdmin={isAdmin} />}
                credits={
                    <HeroCredits
                        others={[
                            { label: 'By', value: peopleLine(authors) },
                            { label: 'Narrated by', value: peopleLine(narrators) },
                            { label: 'Genres', value: book.genres?.join(', ') },
                            { label: 'Publisher', value: book.publisher },
                        ]}
                    />
                }
                actions={
                    <>
                        {!book.isProtected && (
                            <Button type="button" variant="primary" size="lg" className="max-md:basis-full" onClick={() => { void begin(); }}>
                                {reads
                                    ? renderNavIcon('EBook', 'h-[1.125rem] w-[1.125rem]')
                                    : <svg aria-hidden="true" width="18" height="18" viewBox="0 0 24 24" fill="currentColor"><polygon points="5 3 19 12 5 21 5 3" /></svg>}
                                {startLabel(book)}
                            </Button>
                        )}
                        {alongside && <Button type="button" size="lg" onClick={() => readAlong(alongside.id)}>Read along</Button>}
                        <HeroIconButton
                            label={book.isFinished ? 'Mark as unread' : 'Mark as read'}
                            active={book.isFinished}
                            onClick={() => { void (book.isFinished ? actions.markUnfinished(book.id) : actions.markFinished(book.id)); }}
                        >
                            <svg aria-hidden="true" width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2.25" strokeLinecap="round" strokeLinejoin="round"><polyline points="20 6 9 17 4 12" /></svg>
                        </HeroIconButton>
                        {!offline && (
                            <>
                                <HeroIconButton label={wantedLabel(book.format, isWanted)} active={isWanted} onClick={() => { void toggleWanted(); }}>
                                    <BookmarkIcon size={20} filled={isWanted} />
                                </HeroIconButton>
                                <HeroRate id={book.id} title={book.title} myRating={book.myRating} serverId={serverId} onChanged={onChanged} />
                                <HeroFavorite kind="titles" id={book.id} serverId={serverId} />
                            </>
                        )}
                        <HeroMoreButton title={book.title} entries={menuEntries()} />
                    </>
                }
                notice={book.isProtected ? (
                    <p className="m-0 mt-4 text-sm" style={{ color: 'var(--vora-text-secondary)' }}>This book is copy protected, so it can&apos;t be opened in Vora.</p>
                ) : started && (
                    <HeroProgress percent={book.progress * 100}>
                        {reads
                            ? `${Math.round(book.progress * 100)}% read`
                            : `${timeLeftLabel(book.lengthSeconds - book.positionSeconds)}${currentChapter ? ` · ${currentChapter.title}` : ''}`}
                    </HeroProgress>
                )}
                overview={book.hidesSpoilers ? HIDDEN_OVERVIEW : book.overview}
                overviewLines={5}
            />
            {linking && <LinkEditionDialog book={book} serverId={serverId} onLinked={onChanged} onClose={() => setLinking(false)} />}
            {downloading && <BookDownloadDialog itemId={book.id} title={book.title} serverId={serverId} onClose={() => setDownloading(false)} />}
            {matching && <BookMatchModal book={{ ...book, author: book.people.find(person => person.isAuthor)?.name ?? '' }} serverId={serverId} onClose={() => setMatching(false)} onMatched={onChanged} />}
            {editing && <EditReadingDetailsModal kind="book" id={book.id} squareCovers={!reads} serverId={serverId} onClose={() => setEditing(false)} onSaved={onChanged} />}

            <div className="space-y-10 px-12 pt-4 max-md:px-4">
                {upNext && <BookUpNextCard upNext={upNext} serverId={serverId} />}
                {book.chapters.length > 1 && (
                    <section>
                        <SectionHeader title="Chapters" subtitle={`${book.chapters.length} chapters`} underline />
                        <ChapterList chapters={shownChapters} currentIndex={currentChapter?.index} onSelect={chapter => actions.listen(book, chapter.startSeconds)} />
                        {book.chapters.length > CHAPTERS_SHOWN && (
                            <Button type="button" size="sm" className="mt-3" aria-expanded={allChapters} onClick={() => setAllChapters(shown => !shown)}>
                                {allChapters ? 'Show less' : `Show all ${book.chapters.length} chapters`}
                            </Button>
                        )}
                    </section>
                )}
                {bookmarks.items.length > 0 && (
                    <section>
                        <SectionHeader title="Bookmarks" underline />
                        <BookmarkList bookmarks={bookmarks} onSelect={bookmark => actions.listen(book, bookmark.positionSeconds)} />
                    </section>
                )}
                {!offline && book.people.length > 0 && (
                    <MediaRow title={reads ? 'Authors' : 'Authors and narrators'} variant="section">
                        {book.people.map(person => (
                            <MediaRowItem key={person.id}>
                                <MediaCard
                                    title={person.name}
                                    captionLines={[[person.isAuthor && 'Author', person.isNarrator && 'Narrator'].filter(Boolean).join(', ')]}
                                    imageUrl={person.imageUrl}
                                    shape="circle"
                                    size="xs"
                                    navId={person.id}
                                    onClick={() => openPerson(person)}
                                />
                            </MediaRowItem>
                        ))}
                    </MediaRow>
                )}
                {book.otherEditions.length > 0 && (
                    <MediaRow title="Other editions" variant="section">
                        {book.otherEditions.map(edition => (
                            <MediaRowItem key={edition.id}>
                                <MediaCard
                                    title={edition.title}
                                    captionLines={isEbook(edition) ? ['E-book'] : [
                                        edition.narrators ? `Narrated by ${edition.narrators}` : 'Audiobook',
                                        [formatLength(edition.lengthSeconds), edition.isAbridged && 'Abridged'].filter(Boolean).join(' · '),
                                    ]}
                                    imageUrl={edition.coverUrl}
                                    shape={coverShape(edition.format)}
                                    size="sm"
                                    progressPercent={edition.progress > 0 && edition.progress < 1 ? edition.progress * 100 : undefined}
                                    navId={edition.id}
                                    onClick={() => actions.open(edition.id)}
                                />
                            </MediaRowItem>
                        ))}
                    </MediaRow>
                )}
                {!offline && <ReadAlongNotes book={book} serverId={serverId} onChanged={onChanged} />}
                {others.length > 0 && (
                    <BookRow title={`More in ${book.seriesName ?? 'this series'}`} books={others} serverId={serverId} onMore={openSeries} onChanged={onChanged} showSeriesPosition />
                )}
                <CatalogCredits credits={book.credits} />
            </div>
        </div>
    );
}

function PeopleLinks({ people, onOpen }: { people: { id: string; name: string }[]; onOpen: (person: { id: string; name: string }) => void }) {
    return (
        <span className="-mx-1.5 -my-1 inline-flex flex-wrap">
            {people.map(person => (
                <Button key={person.id} type="button" variant="link" size="sm" onClick={() => onOpen(person)}>{person.name}</Button>
            ))}
        </span>
    );
}
