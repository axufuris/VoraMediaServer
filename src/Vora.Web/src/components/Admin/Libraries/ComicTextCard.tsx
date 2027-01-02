import { useCallback, useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { libraryAdminService, type ComicTextCoverageVM } from '../../../api/Media/libraryAdminService';
import { useDialog } from '../../../dialogs';
import { useSignalREvent } from '../../../hooks/useSignalREvent';
import { errorDetail } from '../../../utils/apiError';
import { resolveAdminPath } from '../Shell/adminNavData';
import Button from '../../Client/Primitives/Button';
import CoverageStat from './CoverageStat';

const LOOK_AGAIN_MS = 15_000;
const LINK = 'font-semibold text-[var(--vora-accent-text)] hover:underline';

export default function ComicTextCard({ libraryId, serverId }: { libraryId: string; serverId?: string }) {
    const dialog = useDialog();
    const [coverage, setCoverage] = useState<ComicTextCoverageVM | null>(null);
    const [busy, setBusy] = useState(false);
    const isGoing = coverage !== null && (coverage.isRunning || coverage.isWaiting);

    const load = useCallback(async () => {
        try {
            setCoverage(await libraryAdminService.getComicTextCoverage(libraryId, serverId));
        } catch (error) {
            console.error('Failed to load the comic text count', error);
        }
    }, [libraryId, serverId]);

    useEffect(() => {
        const first = window.setTimeout(() => { void load(); }, 0);
        return () => window.clearTimeout(first);
    }, [load]);

    useEffect(() => {
        if (!isGoing) return;
        const again = window.setInterval(() => { void load(); }, LOOK_AGAIN_MS);
        return () => window.clearInterval(again);
    }, [isGoing, load]);

    useSignalREvent<string>('LibraryUpdated', useCallback((updatedId: string) => {
        if (updatedId === libraryId) void load();
    }, [libraryId, load]));

    const refresh = async () => {
        setBusy(true);
        await load();
        setBusy(false);
    };

    const readNow = async () => {
        setBusy(true);
        try {
            await libraryAdminService.readComicText(libraryId, serverId);
            await load();
        } catch (error) {
            await dialog.alert({ title: "Couldn't start reading", message: errorDetail(error, 'Try again in a moment.'), tone: 'danger' });
        } finally {
            setBusy(false);
        }
    };

    const left = coverage ? coverage.total - coverage.ready - coverage.couldNotBeRead : 0;
    const percent = coverage && coverage.total > 0 ? Math.floor((coverage.ready / coverage.total) * 100) : 0;

    return (
        <div className="vora-card p-5 space-y-4">
            <div className="flex items-center justify-between gap-2 max-md:flex-col max-md:items-start max-md:gap-3">
                <h2 className="text-base font-semibold" style={{ color: 'var(--vora-text-primary)' }}>Text for Read aloud</h2>
                <div className="flex items-center gap-2 max-md:flex-wrap">
                    <Button type="button" onClick={() => { void refresh(); }} disabled={busy} size="xs">Refresh</Button>
                    <Button
                        type="button"
                        onClick={() => { void readNow(); }}
                        disabled={busy || isGoing || !coverage?.hasFiles || left + (coverage?.couldNotBeRead ?? 0) === 0}
                        size="xs"
                    >
                        {coverage?.isRunning ? 'Reading…' : coverage?.isWaiting ? 'Waiting its turn…' : 'Read now'}
                    </Button>
                </div>
            </div>
            {!coverage ? (
                <div className="vora-skeleton h-20" />
            ) : coverage.total === 0 ? (
                <p className="text-sm" style={{ color: 'var(--vora-text-muted)' }}>This library has no comics yet.</p>
            ) : (
                <div className="grid grid-cols-2 gap-3 sm:grid-cols-4">
                    <CoverageStat label="Total comics" value={coverage.total.toLocaleString()} />
                    <CoverageStat label="Text read" value={`${coverage.ready.toLocaleString()} (${percent}%)`} />
                    <CoverageStat label="Not read yet" value={left.toLocaleString()} />
                    <CoverageStat label="Couldn't be read" value={coverage.couldNotBeRead.toLocaleString()} warn={coverage.couldNotBeRead > 0} />
                </div>
            )}
            {coverage && !coverage.hasFiles && (
                <p className="text-sm" style={{ color: 'var(--vora-text-secondary)' }}>
                    The server needs its files for reading comics first. <Link to={resolveAdminPath('/admin/read-along', serverId)} className={LINK}>Download them on the Read-Along page</Link>.
                </p>
            )}
            <p className="text-xs" style={{ color: 'var(--vora-text-muted)' }}>
                Before a comic can be read aloud, the server reads the words on its pages. A comic that isn&apos;t read yet can still be read aloud; each page then takes a moment the first time. &quot;Read now&quot; goes through the whole library in the background and tries the ones that couldn&apos;t be read again. It waits while someone is watching or another task runs, carries on where it stopped if the server restarts, and can be stopped on the <Link to={resolveAdminPath('/admin/tasks', serverId)} className={LINK}>Tasks page</Link>.
            </p>
        </div>
    );
}
