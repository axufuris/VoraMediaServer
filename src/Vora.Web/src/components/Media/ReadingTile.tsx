import type { SmartListEntry } from '../../api/Collections/smartListService';
import BookTile from '../Books/BookTile';
import ComicTile from '../Comics/ComicTile';

interface ReadingTileProps {
    entry: SmartListEntry;
    serverId?: string;
    onChanged: () => void;
}

export default function ReadingTile({ entry, serverId, onChanged }: ReadingTileProps) {
    return entry.book
        ? <BookTile book={entry.book} size="md" serverId={serverId} onChanged={onChanged} />
        : <ComicTile series={entry.comicSeries} issue={entry.comicIssue} serverId={serverId} onChanged={onChanged} />;
}
