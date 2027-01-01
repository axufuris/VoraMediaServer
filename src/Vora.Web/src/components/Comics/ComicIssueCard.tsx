import type { MouseEvent } from 'react';
import type { ComicIssueItem } from '../../api/Comics/comicService';
import { issueDetail, issueLabel, issueProgressPercent, readLabel } from '../../utils/comicLabels';
import MediaCard from '../Client/Primitives/MediaCard';
import type { MenuPoint } from '../Client/Primitives/menuEntries';
import type { ComicActions } from './useComicActions';
import DownloadMark from '../Downloads/DownloadMark';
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
    const label = issueLabel(issue);
    const title = namesSeries ? issue.seriesTitle : label;
    return (
        <MediaCard
            title={title}
            captionLines={[note, label, issueDetail(issue)].filter((line): line is string => !!line && line !== title)}
            imageUrl={issue.coverUrl}
            placeholderIcon={issue.hidesSpoilers ? hiddenCoverIcon : undefined}
            size={size}
            fill={fill}
            isPlayed={issue.isFinished}
            progressPercent={issueProgressPercent(issue)}
            bottomLeftBadge={<DownloadMark id={issue.id} aboveBar={issueProgressPercent(issue) !== undefined} />}
            navId={issue.id}
            onRemove={onRemove}
            onClick={() => actions.openIssue(issue.id)}
            onMenu={at => onMenu(issue, at)}
            onPlay={() => actions.read(issue.id)}
            playLabel={`${readLabel(issue)}: ${issue.title}`}
        />
    );
}
