import { useEffect, useState } from 'react';
import { bookService, type BookUpNext } from '../../api/Books/bookService';
import { onSavedPlace } from './savedPlace';

export function useBookUpNext(bookId: string, serverId: string | undefined, isFinished: boolean): BookUpNext | null {
    const [found, setFound] = useState<{ key: string; upNext: BookUpNext } | null>(null);
    const [asked, setAsked] = useState(0);
    const key = `${serverId ?? ''}|${bookId}`;

    useEffect(() => {
        if (!isFinished) return;
        let current = true;
        bookService.getUpNext(bookId, serverId)
            .then(upNext => { if (current) setFound({ key, upNext }); })
            .catch(error => console.warn('Failed to find what comes next', error));
        return () => { current = false; };
    }, [asked, bookId, isFinished, key, serverId]);

    const isHidden = found?.key === key && found.upNext.book?.hidesSpoilers === true;
    useEffect(() => {
        if (!isHidden) return;
        return onSavedPlace(({ state }) => { if (state.bookId === bookId && state.isFinished) setAsked(count => count + 1); });
    }, [bookId, isHidden]);

    return isFinished && found?.key === key && found.upNext.kind !== 'None' ? found.upNext : null;
}
