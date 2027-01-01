import type { TaggedComicSearchResult } from '../../api/Discovery/searchService';
import { issueProgressPercent, readLabel } from '../../utils/comicLabels';
import { comicSearchLines } from '../../utils/bookSearchLabels';
import MediaCard from '../Client/Primitives/MediaCard';
import { useComicActions } from './useComicActions';
import { useOpenedMenu } from './useOpenedMenu';
import { hiddenCoverIcon } from '../Books/spoilers';

interface ComicSearchResultProps {
    comic: TaggedComicSearchResult;
    showServer: boolean;
    onChanged: () => void;
}

export default function ComicSearchResult({ comic, showServer, onChanged }: ComicSearchResultProps) {
    const actions = useComicActions(comic.serverId, onChanged);
    const { openMenu, menu } = useOpenedMenu();
    const isSeries = comic.kind === 'Series';
    const entries = () => (isSeries ? actions.seriesMenu(comic) : actions.issueMenu({ ...comic, readingOrder: 0 }));
    return (
        <>
            <MediaCard
                title={comic.title}
                captionLines={[...comicSearchLines(comic), ...(showServer ? [comic.serverName] : [])]}
                imageUrl={comic.coverUrl}
                placeholderIcon={comic.hidesSpoilers ? hiddenCoverIcon : undefined}
                size="sm"
                fill
                unplayedCount={isSeries ? comic.unread : undefined}
                isPlayed={isSeries ? comic.issues > 0 && comic.unread === 0 : comic.isFinished}
                progressPercent={isSeries ? undefined : issueProgressPercent(comic)}
                navId={comic.id}
                onClick={() => (isSeries ? actions.openSeries(comic.id) : actions.openIssue(comic.id))}
                onMenu={at => openMenu(comic.title, entries(), at)}
                onPlay={() => { if (isSeries) void actions.readSeries(comic.id); else actions.read(comic.id); }}
                playLabel={`${isSeries ? 'Read' : readLabel(comic)}: ${comic.title}`}
            />
            {menu}
        </>
    );
}
