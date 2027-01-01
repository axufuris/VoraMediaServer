import { useCallback } from 'react';
import type { BookListItem } from '../../api/Books/bookService';
import { usePlayer } from '../../contexts/usePlayer';
import { bookPlayable } from '../../utils/playables';

export function listeningOrder(books: BookListItem[], from: number): BookListItem[] {
    return [books[from], ...books.slice(from + 1).filter(book => !book.isFinished)];
}

export const firstUnfinished = (titles: { isFinished: boolean }[]): number => Math.max(0, titles.findIndex(title => !title.isFinished));

export function useListenThrough(books: BookListItem[], serverId?: string): (bookId: string) => void {
    const { playQueue } = usePlayer();
    return useCallback((bookId: string) => {
        const from = books.findIndex(book => book.id === bookId);
        if (from < 0) return;
        const allFinished = books.every(book => book.isFinished);
        const order = allFinished ? books.slice(from) : listeningOrder(books, from);
        playQueue(order.map(book => bookPlayable(book, serverId)));
    }, [books, playQueue, serverId]);
}
