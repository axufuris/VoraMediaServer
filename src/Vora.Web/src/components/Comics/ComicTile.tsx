import type { ComicIssueItem, ComicSeriesItem } from '../../api/Comics/comicService';
import ComicIssueCard from './ComicIssueCard';
import ComicSeriesCard from './ComicSeriesCard';
import { useComicActions } from './useComicActions';
import { useOpenedMenu } from './useOpenedMenu';

interface ComicTileProps {
    series?: ComicSeriesItem | null;
    issue?: ComicIssueItem | null;
    serverId?: string;
    onChanged: () => void;
}

export default function ComicTile({ series, issue, serverId, onChanged }: ComicTileProps) {
    const actions = useComicActions(serverId, onChanged);
    const { openMenu, menu } = useOpenedMenu();
    return (
        <>
            {series && <ComicSeriesCard series={series} actions={actions} size="md" onMenu={(shown, at) => openMenu(shown.title, actions.seriesMenu(shown), at)} />}
            {issue && <ComicIssueCard issue={issue} actions={actions} size="md" namesSeries onMenu={(shown, at) => openMenu(shown.title, actions.issueMenu(shown), at)} />}
            {menu}
        </>
    );
}
