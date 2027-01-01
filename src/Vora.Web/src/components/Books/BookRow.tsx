import type { ReactNode } from 'react';
import type { BookListItem } from '../../api/Books/bookService';
import MediaRow, { MediaRowItem } from '../Client/Primitives/MediaRow';
import BookCard from './BookCard';
import { useBookActions } from './useBookActions';
import { useBookMenu } from './useBookMenu';

interface BookRowProps {
    title: ReactNode;
    books: BookListItem[];
    serverId?: string;
    onMore?: () => void;
    onChanged: () => void;
    showSeriesPosition?: boolean;
}

export default function BookRow({ title, books, serverId, onMore, onChanged, showSeriesPosition }: BookRowProps) {
    const actions = useBookActions(serverId, onChanged);
    const { openMenu, menu } = useBookMenu(actions);
    return (
        <>
            <MediaRow title={title} variant="section" onMore={onMore}>
                {books.map(book => (
                    <MediaRowItem key={book.id}>
                        <BookCard book={book} showSeriesPosition={showSeriesPosition} onOpen={actions.open} onMenu={openMenu} onListen={actions.listen} />
                    </MediaRowItem>
                ))}
            </MediaRow>
            {menu}
        </>
    );
}
