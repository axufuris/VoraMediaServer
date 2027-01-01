import type { BookListItem } from '../../api/Books/bookService';
import BookCard from './BookCard';
import { useBookActions } from './useBookActions';
import { useBookMenu } from './useBookMenu';

interface BookTileProps {
    book: BookListItem;
    serverId?: string;
    onChanged: () => void;
    size?: 'sm' | 'md';
    fill?: boolean;
    captionLines?: string[];
}

export default function BookTile({ book, serverId, onChanged, size, fill, captionLines }: BookTileProps) {
    const actions = useBookActions(serverId, onChanged);
    const { openMenu, menu } = useBookMenu(actions);
    return (
        <>
            <BookCard book={book} size={size} fill={fill} captionLines={captionLines} onOpen={actions.open} onMenu={openMenu} onStart={actions.start} />
            {menu}
        </>
    );
}
