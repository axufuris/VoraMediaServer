import { useCallback, useMemo } from 'react';
import { useNavigate } from 'react-router-dom';
import { bookService, type ReadingState } from '../../api/Books/bookService';
import { usePlayer } from '../../contexts/usePlayer';
import { useDialog } from '../../dialogs';
import { bookPlayable, type PlayableBook } from '../../utils/playables';
import { listenLabel } from '../../utils/bookProgress';
import { menuAction, menuSeparator, type MenuEntry } from '../Client/Primitives/menuEntries';

export interface ActionableBook extends PlayableBook {
    positionSeconds: number;
    isFinished: boolean;
}

export interface BookActions {
    listen: (book: PlayableBook, atSeconds?: number) => void;
    open: (bookId: string) => void;
    markFinished: (bookId: string) => Promise<boolean>;
    markUnfinished: (bookId: string) => Promise<boolean>;
    startOver: (book: PlayableBook) => Promise<boolean>;
    hide: (bookId: string) => Promise<boolean>;
    menuFor: (book: ActionableBook, options?: { onBookPage?: boolean }) => MenuEntry[];
}

export function useBookActions(serverId?: string, onChanged?: () => void): BookActions {
    const navigate = useNavigate();
    const dialog = useDialog();
    const { currentMedia, isPlaying, playMedia, seek, setMinimized, togglePlayPause } = usePlayer();

    const listen = useCallback((book: PlayableBook, atSeconds?: number) => {
        if (currentMedia?.playbackContextType === 'Audiobook' && currentMedia.id === book.id) {
            if (atSeconds !== undefined) seek(atSeconds);
            if (!isPlaying) togglePlayPause();
            setMinimized(false);
            return;
        }
        playMedia(bookPlayable(book, serverId, atSeconds));
    }, [currentMedia, isPlaying, playMedia, seek, serverId, setMinimized, togglePlayPause]);

    const open = useCallback((bookId: string) => {
        navigate(serverId ? `/server/${serverId}/book/${bookId}` : `/book/${bookId}`);
    }, [navigate, serverId]);

    const send = useCallback(async (request: (bookId: string, serverId?: string) => Promise<ReadingState>, bookId: string) => {
        try {
            await request(bookId, serverId);
            onChanged?.();
            return true;
        } catch (error) {
            console.error('Failed to change the book', error);
            await dialog.alert({ title: 'Could not save that', message: 'Please try again.', tone: 'danger' });
            return false;
        }
    }, [dialog, onChanged, serverId]);

    return useMemo<BookActions>(() => {
        const actions: BookActions = {
            listen,
            open,
            markFinished: bookId => send(bookService.markFinished, bookId),
            markUnfinished: bookId => send(bookService.markUnfinished, bookId),
            startOver: async book => {
                const reset = await send(bookService.startOver, book.id);
                if (reset) listen(book, 0);
                return reset;
            },
            hide: bookId => send(bookService.hideFromContinueListening, bookId),
            menuFor: (book, options) => {
                const started = book.positionSeconds > 0 || book.isFinished;
                return [
                    ...(options?.onBookPage ? [] : [
                        menuAction('listen', listenLabel(book), () => listen(book)),
                        menuAction('open', 'Go to book', () => open(book.id)),
                        menuSeparator('marks'),
                    ]),
                    book.isFinished
                        ? menuAction('unread', 'Mark as unread', () => { void actions.markUnfinished(book.id); })
                        : menuAction('read', 'Mark as read', () => { void actions.markFinished(book.id); }),
                    ...(started ? [menuAction('start-over', 'Start over', () => { void actions.startOver(book); })] : []),
                ];
            },
        };
        return actions;
    }, [listen, open, send]);
}
