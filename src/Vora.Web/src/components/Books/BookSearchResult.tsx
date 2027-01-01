import type { TaggedBookSearchResult } from '../../api/Discovery/searchService';
import { bookSearchLines } from '../../utils/bookSearchLabels';
import BookTile from './BookTile';

interface BookSearchResultProps {
    book: TaggedBookSearchResult;
    showServer: boolean;
    onChanged: () => void;
}

export default function BookSearchResult({ book, showServer, onChanged }: BookSearchResultProps) {
    return <BookTile book={book} serverId={book.serverId} onChanged={onChanged} fill captionLines={[...bookSearchLines(book), ...(showServer ? [book.serverName] : [])]} />;
}
