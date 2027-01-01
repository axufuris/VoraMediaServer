import { useCallback, useEffect, useState } from 'react';
import type { ReadingType } from '../../api/Discovery/readingRequestService';
import { watchlistService } from '../../api/Watchlist/watchlistService';
import { useDialog } from '../../dialogs';
import { useWatchlistUpdated } from '../../hooks/useWatchlistUpdated';

interface WantableBook {
    id: string;
    title: string;
    format?: ReadingType;
    coverUrl?: string | null;
}

/** Whether the book or comic series is on the profile's watchlist, and the switch for it. */
export function useWantedBook(book: WantableBook | null, serverId?: string): { isWanted: boolean; toggle: () => Promise<void> } {
    const dialog = useDialog();
    const [known, setKnown] = useState<{ id: string; isWanted: boolean } | null>(null);
    const [version, setVersion] = useState(0);
    const bookId = book?.id;
    useWatchlistUpdated(serverId, useCallback(() => setVersion(count => count + 1), []));

    useEffect(() => {
        if (!bookId) return;
        let current = true;
        watchlistService.check({ mediaItemId: bookId }, serverId)
            .then(isWanted => { if (current) setKnown({ id: bookId, isWanted }); })
            .catch(error => console.error('Failed to read the watchlist', error));
        return () => { current = false; };
    }, [bookId, serverId, version]);

    const toggle = async () => {
        if (!book) return;
        try {
            const isWanted = await watchlistService.toggle(
                { mediaItemId: book.id },
                { type: book.format ?? 'Audiobook', title: book.title, posterUrl: book.coverUrl ?? undefined },
                serverId,
            );
            setKnown({ id: book.id, isWanted });
        } catch (error) {
            console.error('Failed to change the watchlist', error);
            await dialog.alert({ title: 'Could not save that', message: 'Please try again.', tone: 'danger' });
        }
    };

    return { isWanted: known?.id === bookId && known?.isWanted === true, toggle };
}
