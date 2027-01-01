import type { ComicIssueItem } from '../../api/Comics/comicService';
import { useCardsInSteps } from '../../hooks/useCardsInSteps';
import MediaGrid from '../Client/Primitives/MediaGrid';
import MediaRow, { MediaRowItem } from '../Client/Primitives/MediaRow';
import ComicIssueCard from './ComicIssueCard';
import { useComicActions } from './useComicActions';
import { useOpenedMenu } from './useOpenedMenu';

interface ComicIssuesProps {
    issues: ComicIssueItem[];
    serverId?: string;
    onChanged: () => void;
    namesSeries?: boolean;
}

export function ComicIssueGrid({ issues, serverId, onChanged, namesSeries }: ComicIssuesProps) {
    const actions = useComicActions(serverId, onChanged);
    const { openMenu, menu } = useOpenedMenu();
    const shown = useCardsInSteps(issues.length, 80);
    return (
        <>
            <MediaGrid size="sm">
                {issues.slice(0, shown).map(issue => (
                    <ComicIssueCard key={issue.id} issue={issue} actions={actions} namesSeries={namesSeries} fill onMenu={(picked, at) => openMenu(picked.title, actions.issueMenu(picked), at)} />
                ))}
            </MediaGrid>
            {menu}
        </>
    );
}

export function ComicIssueRow({ title, issues, serverId, onChanged }: ComicIssuesProps & { title: string }) {
    const actions = useComicActions(serverId, onChanged);
    const { openMenu, menu } = useOpenedMenu();
    return (
        <>
            <MediaRow title={title} variant="section">
                {issues.map(issue => (
                    <MediaRowItem key={issue.id}>
                        <ComicIssueCard issue={issue} actions={actions} onMenu={(picked, at) => openMenu(picked.title, actions.issueMenu(picked), at)} />
                    </MediaRowItem>
                ))}
            </MediaRow>
            {menu}
        </>
    );
}
