import type { ComicIssueItem, ComicSeriesItem } from '../../api/Comics/comicService';
import ComicIssueCard from './ComicIssueCard';
import ComicSeriesCard from './ComicSeriesCard';
import { useComicActions } from './useComicActions';
import { useComicSeriesMenu } from './useComicSeriesMenu';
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
    const { openMenu: openSeriesMenu, menu: seriesMenu } = useComicSeriesMenu(actions, serverId);
    return (
        <>
            {series && <ComicSeriesCard series={series} actions={actions} size="md" onMenu={openSeriesMenu} />}
            {issue && <ComicIssueCard issue={issue} actions={actions} size="md" namesSeries onMenu={(shown, at) => openMenu(shown.title, actions.issueMenu(shown), at)} />}
            {menu}
            {seriesMenu}
        </>
    );
}
