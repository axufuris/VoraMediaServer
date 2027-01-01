import type { ContinueReadingBook } from '../../api/Books/bookService';
import MediaCard from '../Client/Primitives/MediaCard';
import { menuAction } from '../Client/Primitives/menuEntries';
import PosterRemoveButton from '../Client/Primitives/PosterRemoveButton';
import { useBookActions, type ActionableBook } from './useBookActions';
import { useBookMenu } from './useBookMenu';

interface ContinueReadingTileProps {
    book: ContinueReadingBook;
    serverId?: string;
    onChanged: () => void;
}

export default function ContinueReadingTile({ book, serverId, onChanged }: ContinueReadingTileProps) {
    const actions = useBookActions(serverId, onChanged);
    const { openMenu, menu } = useBookMenu(actions);
    const ebook: ActionableBook = { ...book, format: 'EBook', positionSeconds: 0, isFinished: false };
    const hide = () => { void actions.hide(book.id); };
    return (
        <>
            <MediaCard
                title={book.title}
                captionLines={[book.authors, `${Math.round(book.progress * 100)}% read`].filter((line): line is string => !!line)}
                imageUrl={book.coverUrl}
                progressPercent={Math.max(1, book.progress * 100)}
                navId={book.id}
                onClick={() => actions.start(ebook)}
                onMenu={at => openMenu(ebook, at, [menuAction('hide', 'Remove from Continue Reading', hide)])}
                hoverBadge={<PosterRemoveButton onClick={hide} title="Remove from Continue Reading" />}
            />
            {menu}
        </>
    );
}
