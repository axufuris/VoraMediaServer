import type { CSSProperties, DragEvent, ReactNode } from 'react';
import type { BookListItem } from '../../../api/Books/bookService';
import type { PlaylistDetailsVM, PlaylistItemVM } from '../../../api/Collections/playlistService';
import type { ComicIssueItem } from '../../../api/Comics/comicService';
import { hiddenCoverIcon } from '../../../components/Books/spoilers';
import { useBookActions } from '../../../components/Books/useBookActions';
import { useBookMenu } from '../../../components/Books/useBookMenu';
import { firstUnfinished, useListenThrough } from '../../../components/Books/useListenThrough';
import ArtImage from '../../../components/Client/Primitives/ArtImage';
import Button from '../../../components/Client/Primitives/Button';
import IconButton from '../../../components/Client/Primitives/IconButton';
import type { MenuPoint } from '../../../components/Client/Primitives/menuEntries';
import PlaylistCover from '../../../components/Collections/PlaylistCover';
import { useComicActions } from '../../../components/Comics/useComicActions';
import { useOpenedMenu } from '../../../components/Comics/useOpenedMenu';
import { useMenuTrigger } from '../../../hooks/useMenuTrigger';
import { reorderListProps, reorderRowProps, type TouchReorder } from '../../../hooks/useTouchReorder';
import { bookProgressPercent, formatLength, hasStarted, isEbook, startLabel, timeLeftLabel } from '../../../utils/bookProgress';
import { issueDetail, issueLabel, issueProgressPercent, issueStarted, pagePlace, readLabel } from '../../../utils/comicLabels';
import { readingCount, type ReadingPlaylistType } from '../../../utils/playlistTypes';
import { thumbUrl } from '../../../utils/thumbnails';

interface ReadingPlaylistViewProps {
    playlist: PlaylistDetailsVM;
    type: ReadingPlaylistType;
    serverId?: string;
    canEdit: boolean;
    headerActions: ReactNode;
    onChanged: () => void;
    onStartOver: () => void;
    onRemove: (itemId: string) => void;
    draggedIndex: number | null;
    onDragStart: (e: DragEvent, index: number) => void;
    onDragOver: (e: DragEvent) => void;
    onDrop: (e: DragEvent, index: number) => void;
    touchReorder: TouchReorder;
}

interface ShownTitle {
    itemId: string;
    title: string;
    line: string;
    place?: string;
    coverUrl?: string | null;
    isHidden?: boolean;
    percent?: number;
    isFinished: boolean;
    square: boolean;
    startLabel: string;
    start: () => void;
    open: () => void;
    openMenu: (at: MenuPoint) => void;
}

const present = <T,>(value: T | null | undefined): value is T => value != null;

function bookPlace(book: BookListItem): string | undefined {
    if (!hasStarted(book)) return undefined;
    return isEbook(book) ? `${Math.round(book.progress * 100)}% read` : timeLeftLabel(book.lengthSeconds - book.positionSeconds);
}

export default function ReadingPlaylistView({
    playlist, type, serverId, canEdit, headerActions, onChanged, onStartOver, onRemove, draggedIndex, onDragStart, onDragOver, onDrop, touchReorder,
}: ReadingPlaylistViewProps) {
    const books = playlist.items.map(item => item.book).filter(present);
    const listenFrom = useListenThrough(books, serverId);
    const inThisList = { playlistId: playlist.id, onListen: listenFrom };
    const bookActions = useBookActions(serverId, onChanged, inThisList);
    const comicActions = useComicActions(serverId, onChanged, playlist.id);
    const bookMenu = useBookMenu(bookActions);
    const comicMenu = useOpenedMenu();

    const shownBook = (itemId: string, book: BookListItem): ShownTitle => ({
        itemId,
        title: book.title,
        line: [book.authors, book.seriesName && [book.seriesName, book.seriesPosition].filter(present).join(' '), !isEbook(book) && formatLength(book.lengthSeconds)].filter(Boolean).join(' · '),
        place: bookPlace(book),
        coverUrl: book.coverUrl,
        isHidden: book.hidesSpoilers,
        percent: bookProgressPercent(book),
        isFinished: book.isFinished,
        square: !isEbook(book),
        startLabel: startLabel(book),
        start: () => bookActions.start(book),
        open: () => bookActions.open(book.id),
        openMenu: at => bookMenu.openMenu(book, at),
    });
    const shownIssue = (itemId: string, issue: ComicIssueItem): ShownTitle => ({
        itemId,
        title: issue.seriesTitle,
        line: [issueLabel(issue), issueDetail(issue)].filter(Boolean).join(' · '),
        place: issueStarted(issue) ? pagePlace(issue) : undefined,
        coverUrl: issue.coverUrl,
        isHidden: issue.hidesSpoilers,
        percent: issueProgressPercent(issue),
        isFinished: issue.isFinished,
        square: false,
        startLabel: readLabel(issue),
        start: () => comicActions.read(issue.id),
        open: () => comicActions.openIssue(issue.id),
        openMenu: at => comicMenu.openMenu(issue.title, comicActions.issueMenu(issue), at),
    });
    const shown = ({ id, book, comicIssue }: PlaylistItemVM): ShownTitle | null =>
        book ? shownBook(id, book) : comicIssue ? shownIssue(id, comicIssue) : null;

    const titles = playlist.items.map(shown).filter(present);
    const finished = titles.filter(title => title.isFinished).length;
    const started = finished > 0 || titles.some(title => title.percent !== undefined);
    const upNext = titles[firstUnfinished(titles)];
    const totalSeconds = type === 'Audiobooks' ? books.reduce((sum, book) => sum + book.lengthSeconds, 0) : 0;
    const summary = [
        readingCount(type, titles.length),
        totalSeconds > 0 && formatLength(totalSeconds),
        finished > 0 && `${finished.toLocaleString()} finished`,
    ].filter(Boolean).join(' • ');

    return (
        <div>
            <div className="mb-10 flex flex-col items-center gap-6 sm:flex-row sm:items-end">
                <div className="w-44 shrink-0 sm:w-56">
                    <PlaylistCover imageUrl={playlist.imageUrl} posterUrls={playlist.posterUrls} shape={type === 'Audiobooks' ? 'square' : 'poster'} />
                </div>
                <div className="min-w-0 flex-1 text-center sm:text-left">
                    <div className="mb-1 text-xs font-bold uppercase tracking-widest text-[var(--vora-text-muted)]">Playlist</div>
                    <h1 className="text-3xl font-bold text-[var(--vora-text-primary)] sm:text-5xl">{playlist.name}</h1>
                    {playlist.description && <p className="mt-2 max-w-3xl text-sm text-[var(--vora-text-secondary)]">{playlist.description}</p>}
                    <p className="mt-2 text-sm text-[var(--vora-text-muted)]">{summary}</p>
                    <div className="mt-4 flex flex-wrap items-center justify-center gap-3 sm:justify-start">
                        {upNext && (
                            <Button type="button" variant="primary" size="sm" onClick={upNext.start} title={`${upNext.startLabel}: ${upNext.title}`}>
                                {finished === titles.length ? 'Start again' : started ? 'Continue' : 'Start'}
                            </Button>
                        )}
                        {started && <Button type="button" variant="secondary" size="sm" onClick={onStartOver}>Mark all as unread</Button>}
                        {headerActions}
                    </div>
                </div>
            </div>

            {titles.length === 0 ? (
                <div className="rounded-lg border border-[var(--vora-border-subtle)] bg-[var(--vora-bg-sunken)] px-4 py-12 text-center text-sm text-[var(--vora-text-muted)]">
                    {canEdit
                        ? `Nothing here yet. Right-click or hold any of your ${readingCount(type, 2).split(' ')[1]} and choose Add to playlist.`
                        : 'Nothing in this playlist is available to you right now.'}
                </div>
            ) : (
                <ol {...reorderListProps} className="space-y-1">
                    {titles.map((title, index) => (
                        <ReadingRow
                            key={title.itemId}
                            title={title}
                            index={index}
                            style={touchReorder.rowStyle(index)}
                            dimmed={draggedIndex === index}
                            drag={canEdit ? { onDragStart: e => onDragStart(e, index), onDragOver, onDrop: e => onDrop(e, index) } : undefined}
                            handle={canEdit ? touchReorder.handleProps(index) : undefined}
                            onRemove={canEdit ? () => onRemove(title.itemId) : undefined}
                        />
                    ))}
                </ol>
            )}
            {bookMenu.menu}
            {comicMenu.menu}
        </div>
    );
}

interface ReadingRowProps {
    title: ShownTitle;
    index: number;
    style?: CSSProperties;
    dimmed: boolean;
    drag?: { onDragStart: (e: DragEvent) => void; onDragOver: (e: DragEvent) => void; onDrop: (e: DragEvent) => void };
    handle?: ReturnType<TouchReorder['handleProps']>;
    onRemove?: () => void;
}

function ReadingRow({ title, index, style, dimmed, drag, handle, onRemove }: ReadingRowProps) {
    const trigger = useMenuTrigger(title.openMenu);
    return (
        <li
            {...reorderRowProps(index)}
            {...trigger}
            {...drag}
            draggable={drag !== undefined}
            style={{ ...style, ...trigger?.style }}
            onClick={title.open}
            className={`vora-row-interactive group flex cursor-pointer items-center gap-3 rounded border border-transparent p-2 transition-all max-md:gap-2 max-md:px-1 ${dimmed ? 'opacity-50' : ''}`}
        >
            {handle && (
                <span {...handle} onClick={e => e.stopPropagation()} aria-hidden="true" className="hidden shrink-0 touch-none items-center text-[var(--vora-text-muted)] pointer-coarse:flex">
                    <svg className="h-5 w-5" fill="none" stroke="currentColor" viewBox="0 0 24 24"><path strokeLinecap="round" strokeLinejoin="round" strokeWidth={2} d="M4 8h16M4 16h16" /></svg>
                </span>
            )}
            <span className="w-6 shrink-0 text-right text-sm tabular-nums text-[var(--vora-text-muted)] sm:w-8">{index + 1}</span>
            <div aria-hidden="true" className={`relative w-12 shrink-0 overflow-hidden rounded border border-[var(--vora-border-subtle)] bg-[var(--vora-bg-canvas)] ${title.square ? 'aspect-square' : 'aspect-[2/3]'}`}>
                <ArtImage src={title.coverUrl && thumbUrl(title.coverUrl, 200)} alt="" placeholderIcon={title.isHidden ? hiddenCoverIcon : undefined} />
                {title.percent !== undefined && (
                    <div className="absolute inset-x-0 bottom-0 h-1 bg-[var(--vora-bg-sunken)]">
                        <div className="h-full bg-[var(--vora-accent-500)]" style={{ width: `${title.percent}%` }} />
                    </div>
                )}
            </div>
            <div className="min-w-0 flex-1">
                <div className="truncate text-sm font-semibold text-[var(--vora-text-primary)]">{title.title}</div>
                <div className="truncate text-xs text-[var(--vora-text-muted)]">{title.line}</div>
                {title.place && <div className="truncate text-xs text-[var(--vora-accent-text)]">{title.place}</div>}
            </div>
            {title.isFinished && (
                <span role="img" aria-label="Finished" title="Finished" className="shrink-0 text-[var(--vora-accent-text)]">
                    <svg className="h-5 w-5" fill="none" stroke="currentColor" strokeWidth={2.5} viewBox="0 0 24 24" aria-hidden="true"><path strokeLinecap="round" strokeLinejoin="round" d="M5 13l4 4L19 7" /></svg>
                </span>
            )}
            <Button type="button" variant="secondary" size="xs" className="shrink-0 max-md:hidden" aria-label={`${title.startLabel}: ${title.title}`} onClick={e => { e.stopPropagation(); title.start(); }}>
                {title.startLabel}
            </Button>
            <IconButton
                type="button"
                aria-label={`More for ${title.title}`}
                aria-haspopup="menu"
                onClick={e => { e.stopPropagation(); const box = e.currentTarget.getBoundingClientRect(); title.openMenu({ x: box.left, y: box.bottom }); }}
                className="shrink-0 p-1.5 text-[var(--vora-text-muted)]"
            >
                <svg className="h-4 w-4" viewBox="0 0 24 24" fill="currentColor" aria-hidden="true"><circle cx="5" cy="12" r="1.8" /><circle cx="12" cy="12" r="1.8" /><circle cx="19" cy="12" r="1.8" /></svg>
            </IconButton>
            {onRemove && (
                <IconButton
                    type="button"
                    onClick={e => { e.stopPropagation(); onRemove(); }}
                    aria-label={`Remove ${title.title} from the playlist`}
                    title="Remove from playlist"
                    className="shrink-0 p-1.5 text-[var(--vora-text-muted)] hover:text-[var(--vora-danger-500)]"
                >
                    <svg className="h-4 w-4" fill="none" stroke="currentColor" strokeWidth={2} viewBox="0 0 24 24" aria-hidden="true"><path strokeLinecap="round" strokeLinejoin="round" d="M6 18L18 6M6 6l12 12" /></svg>
                </IconButton>
            )}
        </li>
    );
}
