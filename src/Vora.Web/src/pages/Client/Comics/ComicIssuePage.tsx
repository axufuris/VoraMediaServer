import { useEffect, useState } from 'react';
import { useNavigate, useParams } from 'react-router-dom';
import { comicService, type ComicIssueDetails } from '../../../api/Comics/comicService';
import CatalogCredits from '../../../components/Books/CatalogCredits';
import EditReadingDetailsModal from '../../../components/Books/Editing/EditReadingDetailsModal';
import { HIDDEN_OVERVIEW, hiddenCoverIcon } from '../../../components/Books/spoilers';
import Button from '../../../components/Client/Primitives/Button';
import DetailHero, { HeroChip, HeroIconButton, HeroMoreButton, HeroProgress } from '../../../components/Client/Primitives/DetailHero';
import EmptyState from '../../../components/Client/Primitives/EmptyState';
import MediaRow, { MediaRowItem } from '../../../components/Client/Primitives/MediaRow';
import { logPath } from '../../../components/Admin/logLinks';
import { menuAction, menuChoice, menuSeparator, menuSubmenu } from '../../../components/Client/Primitives/menuEntries';
import ComicCreditRows from '../../../components/Comics/ComicCreditRows';
import ComicIssueCard from '../../../components/Comics/ComicIssueCard';
import { useComicActions } from '../../../components/Comics/useComicActions';
import { useComicChanges } from '../../../components/Comics/useComicChanges';
import BookDownloadDialog from '../../../components/Books/BookDownloadDialog';
import { bookDownloadService } from '../../../api/Books/bookDownloadService';
import { useOpenedMenu } from '../../../components/Comics/useOpenedMenu';
import HeroFavorite from '../../../components/Favorites/HeroFavorite';
import HeroRate from '../../../components/Media/HeroRate';
import ViewerRatings from '../../../components/Media/ViewerRatings';
import { renderNavIcon } from '../../../layouts/parts/navIcons';
import { errorDetail, isMissingOrForbidden } from '../../../utils/apiError';
import { issueStarted, pagePlace, readLabel } from '../../../utils/comicLabels';
import { isOffline } from '../../../offline/offlineMode';
import { formatBytes } from '../../../utils/formatBytes';
import { StorageKeys } from '../../../utils/storageKeys';
import { formatDate } from '../../../utils/serverTime';

export default function ComicIssuePage() {
    const { serverId, id } = useParams<{ serverId?: string; id: string }>();
    const [issue, setIssue] = useState<ComicIssueDetails | null>(null);
    const [failure, setFailure] = useState<{ missing: boolean; message: string } | null>(null);
    const [version, reload] = useComicChanges(issue?.libraryId);

    useEffect(() => {
        if (!id) return;
        let current = true;
        comicService.getIssue(id, serverId)
            .then(found => {
                if (!current) return;
                setIssue(found);
                setFailure(null);
            })
            .catch(error => {
                if (current) setFailure({ missing: isMissingOrForbidden(error), message: errorDetail(error, "The server couldn't load this issue") });
            });
        return () => { current = false; };
    }, [id, serverId, version]);

    if (failure && issue?.id !== id) {
        return failure.missing
            ? <EmptyState title="Issue not found" description="The issue you tried to open doesn't exist or you don't have access to it." />
            : <EmptyState title="Couldn't load this issue" description={failure.message} action={<Button type="button" onClick={reload}>Try again</Button>} />;
    }
    if (!issue || issue.id !== id) return <div className="vora-skeleton h-[28rem] w-full" role="status" aria-label="Loading" />;
    return <LoadedIssue key={issue.id} issue={issue} serverId={serverId} onChanged={reload} />;
}

function LoadedIssue({ issue, serverId, onChanged }: { issue: ComicIssueDetails; serverId?: string; onChanged: () => void }) {
    const navigate = useNavigate();
    const actions = useComicActions(serverId, onChanged);
    const offline = isOffline();
    const isAdmin = !offline && localStorage.getItem(StorageKeys.isServerAdmin) === 'true';
    const { openMenu, menu } = useOpenedMenu();
    const [editing, setEditing] = useState(false);
    const [versionId, setVersionId] = useState<string | undefined>();
    const [downloading, setDownloading] = useState(false);
    const beside = [
        { issue: issue.previous, note: 'Previous issue' },
        { issue: issue.next, note: 'Next issue' },
    ];
    const versions = issue.versions.length > 1 ? [menuSubmenu('version', 'Version', issue.versions.map((each, at) => menuChoice(
        each.id,
        each.format?.toUpperCase() ?? `Version ${at + 1}`,
        each.id === (versionId ?? issue.versions[0].id),
        () => setVersionId(each.id),
        formatBytes(each.sizeBytes),
    )))] : [];
    const download = bookDownloadService.isAllowed(serverId) ? [menuAction('save-file', 'Save file', () => setDownloading(true))] : [];
    const adminEntries = isAdmin
        ? [menuSeparator('admin'), menuAction('edit-details', 'Edit details', () => setEditing(true)), menuAction('edit-panels', 'Edit panels', () => actions.editPanels(issue.id, versionId)), menuAction('view-log', 'View log', () => { void navigate(logPath({ itemId: issue.id, item: issue.title }, serverId)); })]
        : [];

    return (
        <div className="min-h-full pb-20">
            <DetailHero
                backdropSrc={issue.coverUrl}
                softBackdrop
                transitionKey={issue.id}
                posterSrc={issue.coverUrl}
                posterPlaceholderIcon={issue.hidesSpoilers ? hiddenCoverIcon : undefined}
                eyebrow={offline ? issue.seriesTitle : <Button type="button" variant="link" size="sm" className="-ml-1.5" onClick={() => actions.openSeries(issue.seriesId)}>{issue.seriesTitle}</Button>}
                title={issue.title}
                subtitle={issue.storyTitle}
                chips={
                    <>
                        {issue.publisher && <HeroChip>{issue.publisher}</HeroChip>}
                        {issue.releaseDate && <HeroChip>{formatDate(issue.releaseDate, { year: 'numeric', month: 'long', day: 'numeric' })}</HeroChip>}
                        {issue.pageCount > 0 && <HeroChip>{issue.pageCount} {issue.pageCount === 1 ? 'page' : 'pages'}</HeroChip>}
                        {issue.ageRating && <HeroChip>{issue.ageRating}</HeroChip>}
                        {issue.isFinished && <HeroChip tone="accent">Finished</HeroChip>}
                    </>
                }
                ratings={!offline && <ViewerRatings myRating={issue.myRating} serverAdminRating={issue.serverAdminRating} isAdmin={isAdmin} />}
                actions={
                    <>
                        <Button type="button" variant="primary" size="lg" className="max-md:basis-full" onClick={() => actions.read(issue.id, versionId)}>
                            {renderNavIcon('EBook', 'h-[1.125rem] w-[1.125rem]')}
                            {readLabel(issue)}
                        </Button>
                        <HeroIconButton
                            label={issue.isFinished ? 'Mark as unread' : 'Mark as read'}
                            active={issue.isFinished}
                            onClick={() => { void actions.markIssue(issue.id, !issue.isFinished); }}
                        >
                            <svg aria-hidden="true" width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2.25" strokeLinecap="round" strokeLinejoin="round"><polyline points="20 6 9 17 4 12" /></svg>
                        </HeroIconButton>
                        {!offline && <HeroRate id={issue.id} title={issue.title} myRating={issue.myRating} serverId={serverId} onChanged={onChanged} />}
                        {!offline && <HeroFavorite kind="titles" id={issue.id} serverId={serverId} />}
                        <HeroMoreButton title={issue.title} entries={[...actions.issueMarks(issue), ...(offline ? [] : download), ...versions, ...adminEntries]} />
                    </>
                }
                notice={issueStarted(issue) && <HeroProgress percent={issue.progress * 100}>{pagePlace(issue)}</HeroProgress>}
                overview={issue.hidesSpoilers ? HIDDEN_OVERVIEW : issue.overview}
                overviewLines={5}
            />

            <div className="space-y-10 px-12 pt-4 max-md:px-4">
                {(issue.previous || issue.next) && (
                    <MediaRow title="Previous and next issue" variant="section" hasArrows={false}>
                        {beside.map(each => each.issue && (
                            <MediaRowItem key={each.issue.id}>
                                <ComicIssueCard issue={each.issue} actions={actions} note={each.note} onMenu={(picked, at) => openMenu(picked.title, actions.issueMenu(picked), at)} />
                            </MediaRowItem>
                        ))}
                    </MediaRow>
                )}
                {!offline && <ComicCreditRows topics={issue.topics} people={issue.people} libraryId={issue.libraryId} serverId={serverId} ofOneIssue />}
                <CatalogCredits credits={issue.credits} />
            </div>
            {menu}
            {downloading && <BookDownloadDialog itemId={issue.id} title={issue.title} serverId={serverId} onClose={() => setDownloading(false)} />}
            {editing && <EditReadingDetailsModal kind="comicIssue" id={issue.id} serverId={serverId} onClose={() => setEditing(false)} onSaved={onChanged} />}
        </div>
    );
}
