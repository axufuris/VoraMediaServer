import type { BookListItem } from '../../api/Books/bookService';
import { bookCaption, bookProgressPercent } from '../../utils/bookProgress';
import MediaCard from '../Client/Primitives/MediaCard';
import type { MenuPoint } from '../Client/Primitives/menuEntries';

interface BookCardProps {
    book: BookListItem;
    onOpen: (bookId: string) => void;
    onMenu: (book: BookListItem, at: MenuPoint) => void;
    onListen: (book: BookListItem) => void;
    fill?: boolean;
    showSeriesPosition?: boolean;
}

export default function BookCard({ book, onOpen, onMenu, onListen, fill, showSeriesPosition }: BookCardProps) {
    const numbered = showSeriesPosition && book.seriesPosition != null ? [`Book ${book.seriesPosition}`] : undefined;
    return (
        <MediaCard
            item={bookCaption(book)}
            captionLines={numbered}
            imageUrl={book.coverUrl}
            shape="square"
            size="sm"
            fill={fill}
            isPlayed={book.isFinished}
            progressPercent={bookProgressPercent(book)}
            navId={book.id}
            onClick={() => onOpen(book.id)}
            onMenu={at => onMenu(book, at)}
            onPlay={() => onListen(book)}
            playLabel={`Listen to ${book.title}`}
        />
    );
}
