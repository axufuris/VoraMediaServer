import type { MouseEvent } from 'react';
import type { ComicIssueItem } from '../../api/Comics/comicService';
import { issueDetail, issueLabel, issueProgressPercent, readLabel } from '../../utils/comicLabels';
import MediaCard from '../Client/Primitives/MediaCard';
import type { MenuPoint } from '../Client/Primitives/menuEntries';
import type { ComicActions } from './useComicActions';
import { hiddenCoverIcon } from '../Books/spoilers';

interface ComicIssueCardProps {
    issue: ComicIssueItem;
    actions: ComicActions;
    onMenu: (issue: ComicIssueItem, at: MenuPoint) => void;
    namesSeries?: boolean;
    note?: string;
    size?: 'sm' | 'md';
    fill?: boolean;
    onRemove?: (e: MouseEvent) => void;
}

export default function ComicIssueCard({ issue, actions, onMenu, namesSeries, note, size = 'sm', fill, onRemove }: ComicIssueCardProps) {
    const detail = issueDetail(issue);
    return (
        <MediaCard
            title={namesSeries ? issue.seriesTitle : issueLabel(issue)}
            captionLines={[note, namesSeries && issueLabel(issue), detail].filter((line): line is string => !!line)}
            imageUrl={issue.coverUrl}
            placeholderIcon={issue.hidesSpoilers ? hiddenCoverIcon : undefined}
            size={size}
            fill={fill}
            isPlayed={issue.isFinished}
            progressPercent={issueProgressPercent(issue)}
            navId={issue.id}
            onRemove={onRemove}
            onClick={() => actions.openIssue(issue.id)}
            onMenu={at => onMenu(issue, at)}
            onPlay={() => actions.read(issue.id)}
            playLabel={`${readLabel(issue)}: ${issue.title}`}
        />
    );
}
