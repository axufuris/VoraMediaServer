import type { ContinueReadingComic } from '../../api/Comics/comicService';
import { issueLabel, issueProgressPercent, pagePlace } from '../../utils/comicLabels';
import MediaCard from '../Client/Primitives/MediaCard';
import { menuAction, menuSeparator } from '../Client/Primitives/menuEntries';
import PosterRemoveButton from '../Client/Primitives/PosterRemoveButton';
import { useComicActions } from './useComicActions';
import { useOpenedMenu } from './useOpenedMenu';

interface ContinueReadingComicTileProps {
    comic: ContinueReadingComic;
    serverId?: string;
    onChanged: () => void;
}

export default function ContinueReadingComicTile({ comic: { issue, kind }, serverId, onChanged }: ContinueReadingComicTileProps) {
    const actions = useComicActions(serverId, onChanged);
    const { openMenu, menu } = useOpenedMenu();
    const hide = () => { void actions.hide(issue.id); };
    return (
        <>
            <MediaCard
                title={issue.seriesTitle}
                captionLines={[issueLabel(issue), kind === 'Next' ? 'Next issue' : pagePlace(issue)]}
                imageUrl={issue.coverUrl}
                progressPercent={issueProgressPercent(issue)}
                navId={issue.id}
                onClick={() => actions.read(issue.id)}
                onMenu={at => openMenu(issue.title, [
                    menuAction('hide', 'Remove from Continue Reading', hide),
                    menuAction('read', 'Read', () => actions.read(issue.id)),
                    menuAction('open', 'Go to series', () => actions.openSeries(issue.seriesId)),
                    menuSeparator('marks'),
                    menuAction('finished', 'Mark as read', () => { void actions.markIssue(issue.id, true); }),
                    ...(kind === 'Continue' ? [menuAction('start-over', 'Start over', () => { void actions.startOver(issue.id); })] : []),
                ], at)}
                hoverBadge={<PosterRemoveButton onClick={hide} title="Remove from Continue Reading" />}
            />
            {menu}
        </>
    );
}
