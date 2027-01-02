import { useCallback, useMemo } from 'react';
import { useNavigate } from 'react-router-dom';
import { bookService, type BookFormat, type ReadingState } from '../../api/Books/bookService';
import { usePlayer } from '../../contexts/usePlayer';
import { useDialog } from '../../dialogs';
import { useFavorites } from '../../hooks/useFavorites';
import { bookPlayable, type PlayableBook } from '../../utils/playables';
import { hasStarted, isEbook, startLabel } from '../../utils/bookProgress';
import { PLAYLIST_PARAM } from '../../hooks/useNextInPlaylist';
import { menuAction, menuSeparator, type MenuEntry } from '../Client/Primitives/menuEntries';
import { bookSeriesDownload } from '../Downloads/downloadTargets';
import { useDownloadActions } from '../Downloads/useDownloadActions';
import { isOffline } from '../../offline/offlineMode';
import { collectionEntry, useAddToCollection } from '../Collections/addToCollection';
import { bookPlaylistKind, useAddToPlaylist } from '../Collections/addToPlaylist';

export interface ActionableBook extends PlayableBook {
    positionSeconds: number;
    isFinished: boolean;
    progress?: number;
    format?: BookFormat;
    isProtected?: boolean;
    libraryId?: string;
    seriesId?: string | null;
    seriesPosition?: number | null;
}

type StartableBook = PlayableBook & { format?: BookFormat };

export interface BookActions {
    serverId?: string;
    start: (book: StartableBook) => void;
    listen: (book: PlayableBook, atSeconds?: number) => void;
    open: (bookId: string) => void;
    markFinished: (bookId: string) => Promise<boolean>;
    markUnfinished: (bookId: string) => Promise<boolean>;
    startOver: (book: StartableBook) => Promise<boolean>;
    hide: (bookId: string) => Promise<boolean>;
    seriesMarks: (seriesId: string, format: BookFormat, name: string) => MenuEntry[];
    menuFor: (book: ActionableBook, options?: { onBookPage?: boolean }) => MenuEntry[];
}

export interface BookListContext {
    playlistId: string;
    onListen: (bookId: string) => void;
}

export function useBookActions(serverId?: string, onChanged?: () => void, list?: BookListContext): BookActions {
    const navigate = useNavigate();
    const dialog = useDialog();
    const { menuFor: favoriteEntries } = useFavorites(serverId);
    const addToPlaylist = useAddToPlaylist();
    const addToCollection = useAddToCollection();
    const downloads = useDownloadActions(serverId);
    const playlistId = list?.playlistId;
    const onListen = list?.onListen;
    const { currentMedia, isPlaying, playMedia, seek, setMinimized, togglePlayPause } = usePlayer();

    const listen = useCallback((book: PlayableBook, atSeconds?: number) => {
        if (currentMedia?.playbackContextType === 'Audiobook' && currentMedia.id === book.id) {
            if (atSeconds !== undefined) seek(atSeconds);
            if (!isPlaying) togglePlayPause();
            setMinimized(false);
            return;
        }
        if (onListen && atSeconds === undefined) onListen(book.id);
        else playMedia(bookPlayable(book, serverId, atSeconds));
    }, [currentMedia, isPlaying, onListen, playMedia, seek, serverId, setMinimized, togglePlayPause]);

    const open = useCallback((bookId: string) => {
        navigate(serverId ? `/server/${serverId}/book/${bookId}` : `/book/${bookId}`);
    }, [navigate, serverId]);

    const start = useCallback((book: StartableBook, atSeconds?: number) => {
        if (isEbook(book)) {
            const query = playlistId ? `?${new URLSearchParams({ [PLAYLIST_PARAM]: playlistId })}` : '';
            navigate(`${serverId ? `/server/${serverId}` : ''}/read/${book.id}${query}`);
        }
        else listen(book, atSeconds);
    }, [listen, navigate, playlistId, serverId]);

    const attempt = useCallback(async (change: () => Promise<ReadingState | void>) => {
        try {
            await change();
            onChanged?.();
            return true;
        } catch (error) {
            console.error('Failed to change the book', error);
            await dialog.alert({ title: 'Could not save that', message: 'Please try again.', tone: 'danger' });
            return false;
        }
    }, [dialog, onChanged]);

    return useMemo<BookActions>(() => {
        const send = (request: (bookId: string, serverId?: string) => Promise<ReadingState>, bookId: string) => attempt(() => request(bookId, serverId));
        const markSeries = (seriesId: string, finished: boolean, which: { format?: BookFormat; throughBookId?: string }) => { void attempt(() => bookService.markSeries(seriesId, finished, which, serverId)); };
        const actions: BookActions = {
            serverId,
            start,
            listen,
            open,
            markFinished: bookId => send(bookService.markFinished, bookId),
            markUnfinished: bookId => send(bookService.markUnfinished, bookId),
            startOver: async book => {
                const reset = await send(bookService.startOver, book.id);
                if (reset) start(book, 0);
                return reset;
            },
            hide: bookId => send(bookService.hideFromContinueListening, bookId),
            seriesMarks: (seriesId, format, name) => [
                menuAction('read-all', 'Mark all as read', () => markSeries(seriesId, true, { format })),
                menuAction('unread-all', 'Mark all as unread', () => markSeries(seriesId, false, { format })),
                ...downloads.groupMenuFor(bookSeriesDownload(seriesId, name, format, serverId)),
            ],
            menuFor: (book, options) => {
                const started = hasStarted(book) || book.isFinished;
                const { seriesId } = book;
                const offline = isOffline();
                return [
                    ...(options?.onBookPage ? [] : [
                        ...(book.isProtected ? [] : [menuAction('start', startLabel(book), () => start(book))]),
                        menuAction('open', 'Go to book', () => open(book.id)),
                        menuSeparator('marks'),
                    ]),
                    book.isFinished
                        ? menuAction('unread', 'Mark as unread', () => { void actions.markUnfinished(book.id); })
                        : menuAction('read', 'Mark as read', () => { void actions.markFinished(book.id); }),
                    ...(!offline && seriesId && (book.seriesPosition ?? 0) > 1 ? [menuAction('through', 'Mark this and earlier as read', () => markSeries(seriesId, true, { throughBookId: book.id }))] : []),
                    ...(!offline && started && !book.isProtected ? [menuAction('start-over', 'Start over', () => { void actions.startOver(book); })] : []),
                    ...(!offline && addToPlaylist ? [menuAction('playlist', 'Add to playlist…', () => addToPlaylist({ id: book.id, kind: bookPlaylistKind(book.format), serverId }))] : []),
                    ...(!offline && addToCollection && book.libraryId ? [collectionEntry(addToCollection, { id: book.id, libraryId: book.libraryId, serverId })] : []),
                    ...(offline || options?.onBookPage ? [] : favoriteEntries('titles', book.id)),
                    ...(book.isProtected ? [] : downloads.menuFor({ id: book.id, type: isEbook(book) ? 'EBook' : 'Audiobook', title: book.title, line: book.authors ?? undefined, coverUrl: book.coverUrl })),
                ];
            },
        };
        return actions;
    }, [addToCollection, addToPlaylist, attempt, downloads, favoriteEntries, listen, open, serverId, start]);
}
