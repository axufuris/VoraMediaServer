import type { MouseEvent } from 'react';
import type { BookListItem } from '../../api/Books/bookService';
import { bookCaption, bookProgressPercent, coverShape, isEbook } from '../../utils/bookProgress';
import MediaCard from '../Client/Primitives/MediaCard';
import type { MenuPoint } from '../Client/Primitives/menuEntries';
import DownloadMark from '../Downloads/DownloadMark';
import { hiddenCoverIcon } from './spoilers';

interface BookCardProps {
    book: BookListItem;
    onOpen: (bookId: string) => void;
    onMenu: (book: BookListItem, at: MenuPoint) => void;
    onStart: (book: BookListItem) => void;
    size?: 'sm' | 'md';
    fill?: boolean;
    showSeriesPosition?: boolean;
    captionLines?: string[];
    onRemove?: (e: MouseEvent) => void;
    picked?: boolean;
    onPick?: (bookId: string) => void;
}

export default function BookCard({ book, onOpen, onMenu, onStart, size = 'sm', fill, showSeriesPosition, captionLines, onRemove, picked, onPick }: BookCardProps) {
    const numbered = showSeriesPosition && book.seriesPosition != null ? [`Book ${book.seriesPosition}`] : undefined;
    return (
        <MediaCard
            item={bookCaption(book)}
            captionLines={captionLines ?? numbered}
            imageUrl={book.coverUrl}
            placeholderIcon={book.hidesSpoilers ? hiddenCoverIcon : undefined}
            shape={coverShape(book.format)}
            size={size}
            fill={fill}
            isPlayed={book.isFinished}
            progressPercent={bookProgressPercent(book)}
            bottomLeftBadge={<DownloadMark id={book.id} aboveBar={bookProgressPercent(book) !== undefined} />}
            navId={book.id}
            onRemove={onRemove}
            picked={onPick && picked === true}
            onClick={() => (onPick ?? onOpen)(book.id)}
            onMenu={onPick ? undefined : at => onMenu(book, at)}
            onPlay={onPick || book.isProtected ? undefined : () => onStart(book)}
            playLabel={`${isEbook(book) ? 'Read' : 'Listen to'} ${book.title}`}
        />
    );
}
