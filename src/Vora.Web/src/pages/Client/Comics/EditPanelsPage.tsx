import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { useLocation, useNavigate, useParams, useSearchParams } from 'react-router-dom';
import { comicService, type ComicIssueDetails, type ComicPages } from '../../../api/Comics/comicService';
import Button from '../../../components/Client/Primitives/Button';
import EmptyState from '../../../components/Client/Primitives/EmptyState';
import ComicPanelEditor from '../../../components/ComicPanelEditor/ComicPanelEditor';
import type { ComicReaderPage } from '../../../components/ComicReader/comicPages';
import type { ComicPanel } from '../../../components/ComicReader/guidedView';
import { toReaderPages } from '../../../components/Comics/readerPages';
import { errorDetail } from '../../../utils/apiError';

interface Open {
    issue: ComicIssueDetails;
    pages: ComicPages;
}

export default function EditPanelsPage() {
    const { serverId, id } = useParams<{ serverId?: string; id: string }>();
    const versionId = useSearchParams()[0].get('version') ?? undefined;
    return id ? <EditPanels key={`${serverId}/${id}/${versionId}`} issueId={id} versionId={versionId} serverId={serverId} /> : null;
}

function EditPanels({ issueId, versionId, serverId }: { issueId: string; versionId?: string; serverId?: string }) {
    const navigate = useNavigate();
    const cameFromVora = useLocation().key !== 'default';
    const [open, setOpen] = useState<Open | null>(null);
    const [failure, setFailure] = useState<string | null>(null);

    useEffect(() => {
        let current = true;
        Promise.all([comicService.getIssue(issueId, serverId), comicService.getPages(issueId, versionId, serverId)])
            .then(([issue, pages]) => { if (current) setOpen({ issue, pages }); })
            .catch(error => { if (current) setFailure(errorDetail(error, "The server couldn't open this comic")); });
        return () => { current = false; };
    }, [issueId, serverId, versionId]);

    const close = useCallback(() => {
        if (cameFromVora) void navigate(-1);
        else void navigate(`${serverId ? `/server/${serverId}` : ''}/comic/${issueId}`, { replace: true });
    }, [cameFromVora, issueId, navigate, serverId]);

    if (failure) return <EmptyState title="This comic can't be opened" description={failure} action={<Button type="button" onClick={close}>Go back</Button>} />;
    if (!open) return <p role="status" className="p-12 text-center text-sm text-[var(--vora-text-muted)]">Opening the comic…</p>;
    return <OpenEditor {...open} serverId={serverId} onClose={close} />;
}

function OpenEditor({ issue, pages: opened, serverId, onClose }: Open & { serverId?: string; onClose: () => void }) {
    const [pages, setPages] = useState(opened.pages);
    const readerPages = useMemo(() => toReaderPages(pages), [pages]);
    const rightToLeft = opened.direction === 'RightToLeft';
    const { versionId } = opened;
    const renewed = useRef(new Set<number>());

    const load = async ({ panelsAddress }: Pick<ComicReaderPage, 'panelsAddress'>): Promise<ComicPanel[]> => panelsAddress ? comicService.getPanels(panelsAddress, rightToLeft, serverId) : [];
    const reset = async (index: number) => {
        await comicService.savePanels(issue.id, versionId, index, null, serverId);
        const fresh = await comicService.getPages(issue.id, versionId, serverId);
        setPages(fresh.pages);
        return load(toReaderPages(fresh.pages).find(page => page.index === index) ?? {});
    };
    const renew = (page: number) => {
        if (renewed.current.has(page)) return;
        renewed.current.add(page);
        comicService.getPages(issue.id, versionId, serverId)
            .then(fresh => setPages(fresh.pages))
            .catch(error => console.warn('Failed to renew the page addresses', error));
    };

    if (readerPages.length === 0) return <EmptyState title="This comic has no pages" action={<Button type="button" onClick={onClose}>Go back</Button>} />;
    return (
        <ComicPanelEditor
            title={issue.title}
            pages={readerPages}
            rightToLeft={rightToLeft}
            loadPanels={load}
            savePanels={(index, panels) => comicService.savePanels(issue.id, versionId, index, panels, serverId)}
            resetPanels={reset}
            saveCredits={(index, isCredits) => comicService.saveCredits(issue.id, versionId, index, isCredits, serverId)}
            onPageFailed={renew}
            onClose={onClose}
        />
    );
}
