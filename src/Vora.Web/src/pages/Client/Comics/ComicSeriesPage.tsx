import { useEffect, useState } from 'react';
import { useNavigate, useParams, useSearchParams } from 'react-router-dom';
import { comicService, type ComicIssueItem, type ComicSeriesDetails } from '../../../api/Comics/comicService';
import CatalogCredits from '../../../components/Books/CatalogCredits';
import { useWantedBook } from '../../../components/Books/useWantedBook';
import { wantedLabel } from '../../../components/Books/wantedBook';
import { BookmarkIcon } from '../../../components/Client/Primitives/ActionIcons';
import EditReadingDetailsModal from '../../../components/Books/Editing/EditReadingDetailsModal';
import { useNameActions } from '../../../components/Books/Editing/useNameActions';
import Button from '../../../components/Client/Primitives/Button';
import DetailHero, { HeroChip, HeroIconButton, HeroMoreButton, HeroProgress } from '../../../components/Client/Primitives/DetailHero';
import EmptyState from '../../../components/Client/Primitives/EmptyState';
import { logPath } from '../../../components/Admin/logLinks';
import { menuAction, menuSeparator } from '../../../components/Client/Primitives/menuEntries';
import PillNav from '../../../components/Client/Primitives/PillNav';
import SectionHeader from '../../../components/Client/Primitives/SectionHeader';
import ComicCreditRows from '../../../components/Comics/ComicCreditRows';
import { ComicIssueGrid, ComicIssueRow } from '../../../components/Comics/ComicIssues';
import ComicMatchModal from '../../../components/Comics/ComicMatchModal';
import MissingIssues from '../../../components/Comics/MissingIssues';
import { publisherPath } from '../../../components/Comics/comicPaths';
import { useComicActions } from '../../../components/Comics/useComicActions';
import { useComicChanges } from '../../../components/Comics/useComicChanges';
import HeroFavorite from '../../../components/Favorites/HeroFavorite';
import HeroRate from '../../../components/Media/HeroRate';
import ViewerRatings from '../../../components/Media/ViewerRatings';
import { useDialog } from '../../../dialogs';
import { renderNavIcon } from '../../../layouts/parts/navIcons';
import { errorDetail, isMissingOrForbidden } from '../../../utils/apiError';
import { issueCount, pagePlace, seriesFacts, UP_NEXT_LABELS } from '../../../utils/comicLabels';
import { StorageKeys } from '../../../utils/storageKeys';

interface OpenSeries {
    series: ComicSeriesDetails;
    collected: ComicIssueItem[];
}

export default function ComicSeriesPage() {
    const { serverId, id } = useParams<{ serverId?: string; id: string }>();
    const [open, setOpen] = useState<OpenSeries | null>(null);
    const [failure, setFailure] = useState<{ missing: boolean; message: string } | null>(null);
    const [version, reload] = useComicChanges(open?.series.libraryId);

    useEffect(() => {
        if (!id) return;
        let current = true;
        const load = async () => {
            const series = await comicService.getSeries(id, serverId);
            return { series, collected: series.collectedEditions > 0 ? await comicService.getAllIssues({ seriesId: id, collected: true }, serverId) : [] };
        };
        load()
            .then(found => {
                if (!current) return;
                setOpen(found);
                setFailure(null);
            })
            .catch(error => {
                if (current) setFailure({ missing: isMissingOrForbidden(error), message: errorDetail(error, "The server couldn't load this series") });
            });
        return () => { current = false; };
    }, [id, serverId, version]);

    if (failure && open?.series.id !== id) {
        return failure.missing
            ? <EmptyState title="Series not found" description="The series you tried to open doesn't exist or you don't have access to it." />
            : <EmptyState title="Couldn't load this series" description={failure.message} action={<Button type="button" onClick={reload}>Try again</Button>} />;
    }
    if (!open || open.series.id !== id) return <div className="vora-skeleton h-[28rem] w-full" role="status" aria-label="Loading" />;
    return <LoadedSeries key={id} {...open} serverId={serverId} version={version} onChanged={reload} />;
}

function LoadedSeries({ series, collected, serverId, version, onChanged }: OpenSeries & { serverId?: string; version: number; onChanged: () => void }) {
    const navigate = useNavigate();
    const actions = useComicActions(serverId, onChanged);
    const { isWanted, toggle: toggleWanted } = useWantedBook({ id: series.id, title: series.title, format: 'Comic', coverUrl: series.coverUrl }, serverId);
    const [params, setParams] = useSearchParams();
    const { upNext, runs } = series;
    const [firstRunId] = useState(() => (runs.find(run => run.id === upNext?.issue.runId) ?? runs[0])?.id);
    const run = runs.find(each => each.id === params.get('run')) ?? runs.find(each => each.id === firstRunId) ?? runs[0];
    const { publisher } = series;
    const dialog = useDialog();
    const [matching, setMatching] = useState(false);
    const [editing, setEditing] = useState(false);
    const isAdmin = localStorage.getItem(StorageKeys.isServerAdmin) === 'true';
    const refreshDetails = async () => {
        try {
            await comicService.refreshDetails(series.id, serverId);
            await dialog.alert({ title: 'Looking up details', message: 'New details show up here as they arrive.' });
        } catch (error) {
            await dialog.alert({ title: 'Could not refresh the details', message: errorDetail(error, 'Please try again.'), tone: 'danger' });
        }
    };
    const names = useNameActions({ serverId, onChanged });
    const adminEntries = isAdmin ? [
        menuSeparator('admin'),
        menuAction('edit-details', 'Edit details', () => setEditing(true)),
        ...(run ? [menuAction('fix-match', runs.length > 1 ? `Fix match for ${run.title}` : 'Fix match', () => setMatching(true))] : []),
        menuAction('refresh-details', 'Refresh details', () => { void refreshDetails(); }),
        ...names.entriesFor({ kind: 'comicSeries', id: series.id, name: series.title, libraryId: series.libraryId }).slice(1),
        menuAction('view-log', 'View log', () => { void navigate(logPath({ itemId: series.id, item: series.title }, serverId)); }),
    ] : [];

    return (
        <div className="min-h-full pb-20">
            <DetailHero
                backdropSrc={series.coverUrl}
                softBackdrop
                transitionKey={series.id}
                posterSrc={series.coverUrl}
                title={series.title}
                subtitle={
                    <>
                        {publisher && <><Button type="button" variant="link" className="-mx-1.5 -my-1 text-lg!" onClick={() => { void navigate(publisherPath(publisher, series.libraryId, serverId)); }}>{publisher}</Button>{' · '}</>}
                        {seriesFacts(series)}
                    </>
                }
                chips={series.ageRating && <HeroChip>{series.ageRating}</HeroChip>}
                ratings={<ViewerRatings myRating={series.myRating} serverAdminRating={series.serverAdminRating} isAdmin={isAdmin} />}
                actions={
                    <>
                        {upNext && (
                            <Button type="button" variant="primary" size="lg" className="max-md:basis-full" onClick={() => actions.read(upNext.issue.id)}>
                                {renderNavIcon('EBook', 'h-[1.125rem] w-[1.125rem]')}
                                {UP_NEXT_LABELS[upNext.kind]}
                            </Button>
                        )}
                        <HeroIconButton label={wantedLabel('Comic', isWanted)} active={isWanted} onClick={() => { void toggleWanted(); }}>
                            <BookmarkIcon size={20} filled={isWanted} />
                        </HeroIconButton>
                        <HeroRate id={series.id} title={series.title} myRating={series.myRating} serverId={serverId} onChanged={onChanged} />
                        <HeroFavorite kind="titles" id={series.id} serverId={serverId} />
                        <HeroMoreButton title={series.title} entries={[...actions.seriesMarks(series), ...adminEntries]} />
                    </>
                }
                notice={upNext && (upNext.kind === 'Continue'
                    ? <HeroProgress percent={upNext.issue.progress * 100}>{upNext.issue.title} · {pagePlace(upNext.issue)}</HeroProgress>
                    : <p className="m-0 mt-3 text-sm" style={{ color: 'var(--vora-text-secondary)' }}>{upNext.issue.title}</p>)}
                overview={series.overview}
                overviewLines={5}
            />
            {matching && run && <ComicMatchModal series={series} run={run} serverId={serverId} onClose={() => setMatching(false)} onMatched={onChanged} />}
            {editing && <EditReadingDetailsModal kind="comicSeries" id={series.id} serverId={serverId} onClose={() => setEditing(false)} onSaved={onChanged} />}
            {names.dialogs}

            <div className="space-y-10 px-12 pt-4 max-md:px-4">
                {run && (
                    <section>
                        {runs.length > 1 && (
                            <div className="mb-5">
                                <PillNav label="Runs" pills={runs.map(each => ({ key: each.id, label: each.title, current: each.id === run.id, onPick: () => setParams({ run: each.id }, { replace: true }) }))} />
                            </div>
                        )}
                        <SectionHeader title={runs.length > 1 ? run.title : 'Issues'} subtitle={issueCount(run.issues)} underline />
                        <RunIssues key={run.id} seriesId={series.id} runId={run.id} serverId={serverId} version={version} onChanged={onChanged} />
                    </section>
                )}
                {run && <MissingIssues key={run.id} runId={run.id} serverId={serverId} version={version} />}
                {collected.length > 0 && <ComicIssueRow title="Collected editions" issues={collected} serverId={serverId} onChanged={onChanged} />}
                <ComicCreditRows topics={series.topics} people={series.people} libraryId={series.libraryId} serverId={serverId} />
                <CatalogCredits credits={series.credits} />
            </div>
        </div>
    );
}

function RunIssues({ seriesId, runId, serverId, version, onChanged }: { seriesId: string; runId: string; serverId?: string; version: number; onChanged: () => void }) {
    const [issues, setIssues] = useState<ComicIssueItem[] | null>(null);
    const [failure, setFailure] = useState<string | null>(null);

    useEffect(() => {
        let current = true;
        comicService.getAllIssues({ seriesId, runId, collected: false }, serverId)
            .then(found => {
                if (!current) return;
                setIssues(found);
                setFailure(null);
            })
            .catch(error => { if (current) setFailure(errorDetail(error, "The server couldn't load the issues")); });
        return () => { current = false; };
    }, [runId, seriesId, serverId, version]);

    if (issues) return <ComicIssueGrid issues={issues} serverId={serverId} onChanged={onChanged} />;
    if (failure) return <EmptyState title="Couldn't load the issues" description={failure} action={<Button type="button" onClick={onChanged}>Try again</Button>} />;
    return <div className="vora-skeleton h-64 w-full" role="status" aria-label="Loading" />;
}
