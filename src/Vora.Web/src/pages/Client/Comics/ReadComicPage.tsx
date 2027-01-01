import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { useLocation, useNavigate, useParams, useSearchParams } from 'react-router-dom';
import { readingActivityService } from '../../../api/Books/readingActivityService';
import { comicService, type ComicIssueDetails, type ComicPages, type ComicReadingState } from '../../../api/Comics/comicService';
import Button from '../../../components/Client/Primitives/Button';
import EmptyState from '../../../components/Client/Primitives/EmptyState';
import ComicReader from '../../../components/ComicReader/ComicReader';
import { isGuided, rememberGuided } from '../../../components/Comics/guidedSeries';
import { toReaderPages } from '../../../components/Comics/readerPages';
import { onSavedComic } from '../../../components/Comics/savedPlace';
import { isStripComic, rememberStripView, stripView } from '../../../components/Comics/stripViews';
import { useComicPlace } from '../../../components/Comics/useComicPlace';
import { useVoraVoices } from '../../../components/Voices/useVoraVoices';
import { useDialog } from '../../../dialogs';
import { PLAYLIST_PARAM, useNextInPlaylist, type NextInPlaylist } from '../../../hooks/useNextInPlaylist';
import { errorDetail } from '../../../utils/apiError';
import { issueStarted } from '../../../utils/comicLabels';

const FAILED = "The server couldn't open this comic";
const FAR_IN = 5;
const ADDRESSES_KEPT_MS = 60 * 60_000;

interface OpenComic {
    issue: ComicIssueDetails;
    pages: ComicPages;
}

interface ReturnState {
    cameFromVora?: boolean;
}

export default function ReadComicPage() {
    const { serverId, id } = useParams<{ serverId?: string; id: string }>();
    return id ? <ReadComic key={`${serverId}/${id}`} issueId={id} serverId={serverId} /> : null;
}

async function earlierUnread(issue: ComicIssueDetails, serverId?: string): Promise<{ throughIssueId: string; question: string } | null> {
    const { previous } = issue;
    if (!previous || issue.isCollected || issue.isFinished || issueStarted(issue)) return null;
    const { upNext } = await comicService.getSeries(issue.seriesId, serverId);
    if (upNext?.kind !== 'Start' || upNext.issue.isCollected) return null;
    const first = upNext.issue;
    const earlier = issue.readingOrder - first.readingOrder;
    if (earlier < FAR_IN) return null;
    const numbered = first.runId === previous.runId && first.kind === previous.kind && first.number && previous.number;
    return { throughIssueId: previous.id, question: numbered ? `Mark issues ${first.number}–${previous.number} as read?` : `Mark the ${earlier} before this one as read?` };
}

function ReadComic({ issueId, serverId }: { issueId: string; serverId?: string }) {
    const navigate = useNavigate();
    const dialog = useDialog();
    const location = useLocation();
    const cameFromVora = (location.state as ReturnState | null)?.cameFromVora ?? location.key !== 'default';
    const versionId = useSearchParams()[0].get('version') ?? undefined;
    const { playlistId, next: nextInPlaylist } = useNextInPlaylist(issueId, serverId);
    const [open, setOpen] = useState<OpenComic | null>(null);
    const [failure, setFailure] = useState<string | null>(null);
    const root = serverId ? `/server/${serverId}` : '';

    useEffect(() => {
        let current = true;
        const load = async () => {
            const [issue, pages] = await Promise.all([comicService.getIssue(issueId, serverId), comicService.getPages(issueId, versionId, serverId)]);
            const earlier = await earlierUnread(issue, serverId).catch(error => {
                console.warn('Failed to check the earlier issues', error);
                return null;
            });
            if (!current) return;
            if (earlier && await dialog.confirm({ title: earlier.question, message: `You are starting ${issue.title}.`, confirmText: 'Mark as read', cancelText: 'Not now' })) {
                await comicService.markSeries(issue.seriesId, true, earlier.throughIssueId, serverId).catch(error => console.warn('Failed to mark the earlier issues', error));
            }
            if (current) setOpen({ issue, pages });
        };
        load().catch(error => { if (current) setFailure(errorDetail(error, FAILED)); });
        return () => { current = false; };
    }, [dialog, issueId, serverId, versionId]);

    const toIssue = useCallback(() => { void navigate(`${root}/comic/${issueId}`, { replace: true }); }, [issueId, navigate, root]);
    const close = useCallback(() => {
        if (cameFromVora) void navigate(-1);
        else toIssue();
    }, [cameFromVora, navigate, toIssue]);
    const readNext = useCallback((nextId: string) => {
        const state: ReturnState = { cameFromVora };
        const query = playlistId ? `?${new URLSearchParams({ [PLAYLIST_PARAM]: playlistId })}` : '';
        void navigate(`${root}/read-comic/${nextId}${query}`, { replace: true, state });
    }, [cameFromVora, navigate, playlistId, root]);
    const seriesNext = open?.issue.next;
    const nextIsHidden = !playlistId && seriesNext?.hidesSpoilers === true;
    useEffect(() => {
        if (!nextIsHidden) return;
        let current = true;
        const stop = onSavedComic(state => {
            if (state.issueId !== issueId || !state.isFinished) return;
            comicService.getIssue(issueId, serverId)
                .then(({ next: shown }) => { if (current) setOpen(before => before && { ...before, issue: { ...before.issue, next: shown } }); })
                .catch(error => console.warn('Failed to show the next issue', error));
        });
        return () => {
            current = false;
            stop();
        };
    }, [issueId, nextIsHidden, serverId]);
    const next = playlistId ? nextInPlaylist : seriesNext ? { id: seriesNext.id, title: seriesNext.title, detail: seriesNext.storyTitle, coverUrl: seriesNext.coverUrl, hidesSpoilers: seriesNext.hidesSpoilers } : null;

    if (failure) return <EmptyState title="This comic can't be opened" description={failure} action={<Button type="button" onClick={toIssue}>Go to issue</Button>} />;
    if (!open) return <p role="status" className="p-12 text-center text-sm text-[var(--vora-text-muted)]">Opening the comic…</p>;
    return <OpenReader {...open} serverId={serverId} next={next} onClose={close} onNext={readNext} />;
}

interface OpenReaderProps extends OpenComic {
    serverId?: string;
    next: NextInPlaylist | null;
    onClose: () => void;
    onNext: (issueId: string) => void;
}

function OpenReader({ issue, pages: opened, serverId, next, onClose, onNext }: OpenReaderProps) {
    const dialog = useDialog();
    const [pages, setPages] = useState(opened.pages);
    const [start, setStart] = useState({ page: opened.startPage, opening: 0 });
    const renewal = useRef<{ busy: boolean; at: number; failed: Set<number>; reported: Set<number> }>({ busy: false, at: 0, failed: new Set(), reported: new Set() });

    const readerPages = useMemo(() => toReaderPages(pages), [pages]);

    const askToMove = useCallback(async (state: ComicReadingState) => {
        const goes = await dialog.confirm({
            title: 'Keep reading from there?',
            message: `You were on page ${state.pageIndex + 1} ${state.deviceName ? `on ${state.deviceName}` : 'on another device'}.`,
            confirmText: 'Go there',
            cancelText: 'Stay here',
        });
        if (goes) setStart(before => ({ page: state.pageIndex, opening: before.opening + 1 }));
        return goes;
    }, [dialog]);
    const voice = useRef<string | null>(null);
    const savePage = useComicPlace({ issueId: issue.id, serverId, voice, opened: issue.state, onMovedElsewhere: askToMove });

    const renewAddresses = (page: number) => {
        const last = renewal.current;
        if (last.busy) return;
        if (Date.now() - last.at > ADDRESSES_KEPT_MS) last.failed.clear();
        if (last.failed.has(page)) {
            if (!last.reported.has(page)) readingActivityService.report({ kind: 'page', message: 'The page could not be shown, also not with a new address.', itemId: issue.id, position: `page ${page + 1}` }, serverId);
            last.reported.add(page);
            return;
        }
        last.failed.add(page);
        last.busy = true;
        comicService.getPages(issue.id, opened.versionId, serverId)
            .then(fresh => {
                last.at = Date.now();
                setPages(fresh.pages);
            })
            .catch(error => console.warn('Failed to renew the page addresses', error))
            .finally(() => { last.busy = false; });
    };

    const voraVoices = useVoraVoices(serverId);
    const findPanels = useCallback((address: string, rightToLeft: boolean) => comicService.getPanels(address, rightToLeft, serverId), [serverId]);
    const findText = useCallback((address: string, rightToLeft: boolean) => comicService.getText(address, rightToLeft, serverId), [serverId]);

    const isStrip = isStripComic(readerPages);
    return (
        <ComicReader
            key={start.opening}
            title={issue.title}
            pages={readerPages}
            startPage={start.page}
            rightToLeft={opened.direction === 'RightToLeft'}
            onProgress={savePage}
            onAloudChange={name => { voice.current = name; }}
            onClose={onClose}
            onPageFailed={renewAddresses}
            findPanels={findPanels}
            findText={findText}
            voraVoices={voraVoices}
            startsGuided={isGuided(issue.seriesId)}
            onGuidedChange={guided => rememberGuided(issue.seriesId, guided)}
            ownView={isStrip ? stripView(issue.seriesId) : undefined}
            onOwnView={view => rememberStripView(issue.seriesId, view)}
            next={next ? { title: next.title, detail: next.detail, coverUrl: next.coverUrl, hidesSpoilers: next.hidesSpoilers, onRead: () => onNext(next.id) } : undefined}
        />
    );
}
