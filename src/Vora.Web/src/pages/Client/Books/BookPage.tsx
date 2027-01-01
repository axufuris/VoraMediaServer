import { useCallback, useEffect, useRef, useState } from 'react';
import { useNavigate, useParams } from 'react-router-dom';
import { bookService, type BookDetails, type BookListItem } from '../../../api/Books/bookService';
import { readAlongService } from '../../../api/Books/readAlongService';
import { useDialog } from '../../../dialogs';
import BookmarkList from '../../../components/Books/BookmarkList';
import BookRow from '../../../components/Books/BookRow';
import ChapterList from '../../../components/Books/ChapterList';
import { placeElsewhere, placeQuestion, readableAlong } from '../../../components/Books/placeElsewhere';
import LinkEditionDialog from '../../../components/Books/LinkEditionDialog';
import ReadAlongNotes from '../../../components/Books/ReadAlongNotes';
import { useBookActions } from '../../../components/Books/useBookActions';
import { onSavedPlace } from '../../../components/Books/savedPlace';
import { useBookmarks } from '../../../components/Books/useBookmarks';
import { useWantedBook } from '../../../components/Books/useWantedBook';
import { wantedLabel } from '../../../components/Books/wantedBook';
import { BookmarkIcon } from '../../../components/Client/Primitives/ActionIcons';
import ActionMenu from '../../../components/Client/Primitives/ActionMenu';
import Button from '../../../components/Client/Primitives/Button';
import DetailHero, { HeroChip, HeroCredits, HeroIconButton } from '../../../components/Client/Primitives/DetailHero';
import EmptyState from '../../../components/Client/Primitives/EmptyState';
import MediaCard from '../../../components/Client/Primitives/MediaCard';
import MediaRow, { MediaRowItem } from '../../../components/Client/Primitives/MediaRow';
import { menuAction, menuSeparator, type MenuPoint } from '../../../components/Client/Primitives/menuEntries';
import SectionHeader from '../../../components/Client/Primitives/SectionHeader';
import { useSignalREvent } from '../../../hooks/useSignalREvent';
import { errorDetail, isMissingOrForbidden } from '../../../utils/apiError';
import { chapterAt, coverShape, formatLength, hasStarted, isEbook, startLabel, timeLeftLabel } from '../../../utils/bookProgress';
import { renderNavIcon } from '../../../layouts/parts/navIcons';
import { StorageKeys } from '../../../utils/storageKeys';
import { serverVault } from '../../../utils/serverVault';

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
    const navigate = useNavigate();
    const dialog = useDialog();
    const actions = useBookActions(serverId, onChanged);
    const { isWanted, toggle: toggleWanted } = useWantedBook(book, serverId);
    const bookmarks = useBookmarks(book.id, serverId);
    const [menuAt, setMenuAt] = useState<MenuPoint | null>(null);
    const [linking, setLinking] = useState(false);
    const [allChapters, setAllChapters] = useState(false);
    const [inSeries, setInSeries] = useState<BookListItem[]>([]);

    const { seriesId, libraryId } = book;
    useEffect(() => {
        if (!seriesId) return;
        let current = true;
        bookService.getBooks({ libraryId, seriesId, sort: 'Series' }, serverId)
            .then(page => { if (current) setInSeries(page.items); })
            .catch(error => console.error('Failed to load the series', error));
        return () => { current = false; };
    }, [libraryId, seriesId, serverId, book.isFinished]);

    const libraryPath = `${serverId ? `/server/${serverId}` : ''}/library/${libraryId}`;
    const openPerson = (person: { id: string; name: string }) => navigate(`${libraryPath}?${new URLSearchParams({ person: person.id, name: person.name })}`);
    const openSeries = () => {
        if (seriesId) navigate(`${libraryPath}?${new URLSearchParams({ series: seriesId, name: book.seriesName ?? '' })}`);
    };

    const isAdmin = localStorage.getItem(StorageKeys.isServerAdmin) === 'true';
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
        ...(isAdmin ? [
            menuSeparator('editions'),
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
        const elsewhere = reads ? null : await placeElsewhere(book, serverId);
        if (elsewhere && await dialog.confirm(placeQuestion(book, elsewhere))) actions.listen(book, elsewhere.positionSeconds);
        else actions.start(book);
    };
    const started = hasStarted(book);
    const currentChapter = started ? chapterAt(book.chapters, book.positionSeconds) : undefined;
    const shownChapters = allChapters ? book.chapters : book.chapters.slice(0, CHAPTERS_SHOWN);
    const others = inSeries.filter(other => other.id !== book.id);
    const authors = book.people.filter(person => person.isAuthor);
    const narrators = book.people.filter(person => person.isNarrator);

    return (
        <div className="min-h-full pb-20">
            <DetailHero
                backdropSrc={book.coverUrl}
                softBackdrop
                transitionKey={book.id}
                posterSrc={book.coverUrl}
                posterShape={coverShape(book.format)}
                eyebrow={book.seriesName && (
                    <Button type="button" variant="link" size="sm" className="-ml-1.5" onClick={openSeries}>
                        {book.seriesPosition != null ? `${book.seriesName}, book ${book.seriesPosition}` : book.seriesName}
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
                        {book.isAbridged && <HeroChip>Abridged</HeroChip>}
                        {book.isFinished && <HeroChip tone="accent">Finished</HeroChip>}
                    </>
                }
                credits={
                    <HeroCredits
                        others={[
                            { label: 'By', value: authors.length > 0 && <PeopleLinks people={authors} onOpen={openPerson} /> },
                            { label: 'Narrated by', value: narrators.length > 0 && <PeopleLinks people={narrators} onOpen={openPerson} /> },
                            { label: 'Publisher', value: book.publisher },
                        ]}
                    />
                }
                actions={
                    <>
                        {!book.isProtected && (
                            <Button type="button" variant="primary" size="lg" onClick={() => { void begin(); }}>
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
                        <HeroIconButton label={wantedLabel(book.format, isWanted)} active={isWanted} onClick={() => { void toggleWanted(); }}>
                            <BookmarkIcon size={20} filled={isWanted} />
                        </HeroIconButton>
                        <MoreButton onOpen={setMenuAt} />
                    </>
                }
                notice={book.isProtected ? (
                    <p className="m-0 mt-4 text-sm" style={{ color: 'var(--vora-text-secondary)' }}>This book is copy protected, so it can&apos;t be opened in Vora.</p>
                ) : started && (
                    <div className="mt-4 max-w-sm max-md:mx-auto">
                        <div className="h-1 overflow-hidden rounded-full" style={{ background: 'var(--vora-border-strong)' }}>
                            <div className="h-full" style={{ width: `${Math.max(1, book.progress * 100)}%`, background: 'var(--vora-accent-500)' }} />
                        </div>
                        <p className="m-0 mt-2 text-sm" style={{ color: 'var(--vora-text-secondary)' }}>
                            {reads
                                ? `${Math.round(book.progress * 100)}% read`
                                : `${timeLeftLabel(book.lengthSeconds - book.positionSeconds)}${currentChapter ? ` · ${currentChapter.title}` : ''}`}
                        </p>
                    </div>
                )}
                overview={book.overview}
                overviewLines={5}
            />
            {menuAt && <ActionMenu at={menuAt} title={book.title} entries={menuEntries()} onClose={() => setMenuAt(null)} />}
            {linking && <LinkEditionDialog book={book} serverId={serverId} onLinked={onChanged} onClose={() => setLinking(false)} />}

            <div className="space-y-10 px-12 pt-4 max-md:px-4">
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
                {book.people.length > 0 && (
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
                <ReadAlongNotes book={book} serverId={serverId} onChanged={onChanged} />
                {others.length > 0 && (
                    <BookRow title={`More in ${book.seriesName ?? 'this series'}`} books={others} serverId={serverId} onMore={openSeries} onChanged={onChanged} showSeriesPosition />
                )}
            </div>
        </div>
    );
}

function MoreButton({ onOpen }: { onOpen: (at: MenuPoint) => void }) {
    const [holder, setHolder] = useState<HTMLSpanElement | null>(null);
    return (
        <span ref={setHolder} className="inline-flex">
            <HeroIconButton
                label="More"
                onClick={() => {
                    const box = holder?.getBoundingClientRect();
                    if (box) onOpen({ x: box.left, y: box.bottom + 6 });
                }}
            >
                <svg aria-hidden="true" width="20" height="20" viewBox="0 0 24 24" fill="currentColor"><path d="M6 10a2 2 0 100 4 2 2 0 000-4zm6 0a2 2 0 100 4 2 2 0 000-4zm6 0a2 2 0 100 4 2 2 0 000-4z" /></svg>
            </HeroIconButton>
        </span>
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
