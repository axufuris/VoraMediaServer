import { useEffect, useState } from 'react';
import { readingRequestService, type ReadingRequestOutcome, type ReadingRequestType, type RequestableTitle } from '../../api/Discovery/readingRequestService';
import { useDialog } from '../../dialogs';
import MediaCard from '../Client/Primitives/MediaCard';
import MediaRow, { MediaRowItem } from '../Client/Primitives/MediaRow';
import { discoveryBadge } from '../Discovery/discoveryBadge';
import { requestOutcomeText } from '../Discovery/readingRequestText';
import RequestTitleModal from '../Discovery/RequestTitleModal';
import { issueCount } from '../../utils/comicLabels';

const ONE_COMIC: ReadingRequestType = { type: 'Comic', letsPersonChoose: false, startsOnBoth: false };

interface MissingIssuesProps {
    runId: string;
    serverId?: string;
    version: number;
}

/** The issues of a run that aren't in the library, each to be requested by itself. Drawn only when there are some. */
export default function MissingIssues({ runId, serverId, version }: MissingIssuesProps) {
    const dialog = useDialog();
    const [issues, setIssues] = useState<RequestableTitle[]>([]);
    const [selected, setSelected] = useState<RequestableTitle | null>(null);

    useEffect(() => {
        let current = true;
        readingRequestService.getMissingIssues(runId, serverId).then(found => { if (current) setIssues(found); });
        return () => { current = false; };
    }, [runId, serverId, version]);

    if (issues.length === 0) return null;

    const handleRequested = (issue: RequestableTitle, outcome: ReadingRequestOutcome) => {
        setSelected(null);
        setIssues(known => known.map(each => each.externalId === issue.externalId ? { ...each, requestStatus: outcome.requestStatus } : each));
        void dialog.alert({ title: 'Requested', message: requestOutcomeText(issue.title, outcome) });
    };

    return (
        <>
            <MediaRow title="Missing from this series" variant="section" subtitle={issueCount(issues.length)}>
                {issues.map(issue => (
                    <MediaRowItem key={issue.externalId}>
                        <MediaCard
                            title={`#${issue.issueNumber ?? ''}`}
                            captionLines={[issue.description, issue.releaseDate?.slice(0, 4)].filter((line): line is string => !!line)}
                            imageUrl={issue.coverUrl}
                            size="sm"
                            badge={discoveryBadge(issue, false)}
                            navId={issue.externalId}
                            onClick={() => setSelected(issue)}
                        />
                    </MediaRowItem>
                ))}
            </MediaRow>
            {selected && (
                <RequestTitleModal
                    title={selected}
                    type={ONE_COMIC}
                    serverId={serverId}
                    onClose={() => setSelected(null)}
                    onRequested={outcome => handleRequested(selected, outcome)}
                    onOpenInLibrary={() => setSelected(null)}
                />
            )}
        </>
    );
}
