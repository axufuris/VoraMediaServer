import { useState } from 'react';
import { useCardsInSteps } from '../../hooks/useCardsInSteps';
import type { BookListItem } from '../../api/Books/bookService';
import MediaGrid from '../Client/Primitives/MediaGrid';
import { menuAction } from '../Client/Primitives/menuEntries';
import { isServerAdmin } from '../../utils/isServerAdmin';
import BookCard from './BookCard';
import BookMatchModal from './BookMatchModal';
import type { Selection } from './Selecting/useSelection';
import { useBookActions } from './useBookActions';
import { useBookMenu } from './useBookMenu';

interface BookGridProps {
    books: BookListItem[];
    serverId?: string;
    onChanged: () => void;
    showSeriesPosition?: boolean;
    selection?: Selection;
}

export default function BookGrid({ books, serverId, onChanged, showSeriesPosition, selection }: BookGridProps) {
    const [matching, setMatching] = useState<BookListItem | null>(null);
    const actions = useBookActions(serverId, onChanged);
    const { openMenu, menu } = useBookMenu(actions);
    const shown = useCardsInSteps(books.length, 80);
    return (
        <>
            <MediaGrid size="sm">
                {books.slice(0, shown).map(book => (
                    <BookCard key={book.id} book={book} fill showSeriesPosition={showSeriesPosition} onOpen={actions.open} onMenu={(each, at) => openMenu(each, at, [], isServerAdmin() ? [menuAction('match', 'Fix match…', () => setMatching(each))] : [])} onStart={actions.start} picked={selection?.ids.has(book.id)} onPick={selection?.isOn ? selection.toggle : undefined} />
                ))}
            </MediaGrid>
            {menu}
            {matching && <BookMatchModal book={{ ...matching, author: matching.authors ?? '' }} serverId={serverId} onClose={() => setMatching(null)} onMatched={onChanged} />}
        </>
    );
}
