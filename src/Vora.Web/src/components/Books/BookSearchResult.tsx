import type { TaggedBookSearchResult } from '../../api/Discovery/searchService';
import { bookSearchLines } from '../../utils/bookSearchLabels';
import BookCard from './BookCard';
import { useBookActions } from './useBookActions';
import { useBookMenu } from './useBookMenu';

interface BookSearchResultProps {
    book: TaggedBookSearchResult;
    showServer: boolean;
    onChanged: () => void;
}

export default function BookSearchResult({ book, showServer, onChanged }: BookSearchResultProps) {
    const actions = useBookActions(book.serverId, onChanged);
    const { openMenu, menu } = useBookMenu(actions);
    return (
        <>
            <BookCard
                book={book}
                fill
                captionLines={[...bookSearchLines(book), ...(showServer ? [book.serverName] : [])]}
                onOpen={actions.open}
                onMenu={openMenu}
                onStart={actions.start}
            />
            {menu}
        </>
    );
}
