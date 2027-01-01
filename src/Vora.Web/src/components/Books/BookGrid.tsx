import { useCardsInSteps } from '../../hooks/useCardsInSteps';
import type { BookListItem } from '../../api/Books/bookService';
import MediaGrid from '../Client/Primitives/MediaGrid';
import BookCard from './BookCard';
import { useBookActions } from './useBookActions';
import { useBookMenu } from './useBookMenu';

interface BookGridProps {
    books: BookListItem[];
    serverId?: string;
    onChanged: () => void;
    showSeriesPosition?: boolean;
}

export default function BookGrid({ books, serverId, onChanged, showSeriesPosition }: BookGridProps) {
    const actions = useBookActions(serverId, onChanged);
    const { openMenu, menu } = useBookMenu(actions);
    const shown = useCardsInSteps(books.length, 80);
    return (
        <>
            <MediaGrid size="sm">
                {books.slice(0, shown).map(book => (
                    <BookCard key={book.id} book={book} fill showSeriesPosition={showSeriesPosition} onOpen={actions.open} onMenu={openMenu} onListen={actions.listen} />
                ))}
            </MediaGrid>
            {menu}
        </>
    );
}
