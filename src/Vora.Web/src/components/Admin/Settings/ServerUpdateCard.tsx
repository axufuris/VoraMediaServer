import { useCallback, useEffect, useState } from 'react';
import { serverUpdateService, type ServerUpdateApplyVM, type ServerUpdateStatusVM } from '../../../api/System/serverUpdateService';
import { useSignalREvent } from '../../../hooks/useSignalREvent';
import { useDialog } from '../../../dialogs';

function plural(count: number, one: string, many: string): string {
    return `${count} ${count === 1 ? one : many}`;
}

function busyMessage(answer: ServerUpdateApplyVM): string {
    const parts = [
        answer.activeStreams > 0 ? plural(answer.activeStreams, 'stream is playing', 'streams are playing') : null,
        answer.recordings > 0 ? plural(answer.recordings, 'recording is running', 'recordings are running') : null,
        answer.runningTasks > 0 ? plural(answer.runningTasks, 'task is running', 'tasks are running') : null,
    ].filter((part): part is string => part !== null);
    return `${parts.join(', ')}. Updating stops them while Vora restarts, which takes a few minutes. Update now?`;
}

function when(iso: string): string {
    return new Date(iso).toLocaleString();
}

export default function ServerUpdateCard({ serverId }: { serverId?: string }) {
    const dialog = useDialog();
    const [status, setStatus] = useState<ServerUpdateStatusVM | null>(null);
    const [working, setWorking] = useState(false);

    const reload = useCallback(() => {
        serverUpdateService.getStatus(serverId)
            .then(setStatus)
            .catch(() => { /* a server without updates shows no card */ });
    }, [serverId]);

    useEffect(() => { reload(); }, [reload]);
    useSignalREvent('ServerUpdateChanged', reload);

    if (!status) return null;

    const checkNow = async () => {
        setWorking(true);
        try {
            const checked = await serverUpdateService.check(serverId);
            if (checked) setStatus(checked);
        } finally {
            setWorking(false);
        }
    };

    const applyUpdate = async () => {
        if (!status.availableVersion) return;
        const safety = status.bundledDatabase
            ? 'Vora first saves a copy of its database and makes a backup.'
            : 'Vora makes a backup first. It uses your own PostgreSQL, so your own database backups are the safety net.';
        const confirmed = await dialog.confirm({
            title: `Update to Vora ${status.availableVersion}?`,
            message: `${safety} Then it installs the update and restarts, which takes a few minutes.`,
            confirmText: 'Update',
        });
        if (!confirmed) return;
        setWorking(true);
        try {
            let answer = await serverUpdateService.apply(false, serverId);
            if (answer?.outcome === 'Busy') {
                const goAhead = await dialog.confirm({ title: 'Vora is busy', message: busyMessage(answer), confirmText: 'Update now', tone: 'danger' });
                answer = goAhead ? await serverUpdateService.apply(true, serverId) : null;
            }
            if (answer) setStatus(answer.status);
        } finally {
            setWorking(false);
        }
    };

    const attempt = status.lastAttempt;
    const failedAttempt = attempt && !attempt.succeeded && attempt.from === status.currentVersion && !status.updating && !status.failure;

    return (
        <section aria-labelledby="server-update-card-heading" className="vora-card mb-6 flex flex-wrap items-start justify-between gap-4 p-5">
            <div className="min-w-0">
                <h2 id="server-update-card-heading" className="text-base font-semibold text-[var(--vora-text-primary)]">Updates</h2>
                <div className="mt-0.5 max-w-2xl space-y-1 text-sm text-[var(--vora-text-muted)]">
                    {status.updating ? (
                        <p className="text-[var(--vora-text-primary)]">{status.stage}…</p>
                    ) : status.availableVersion ? (
                        <p>
                            <span className="font-semibold text-[var(--vora-text-primary)]">Vora {status.availableVersion} is available.</span>{' '}
                            This server runs {status.currentVersion}.{' '}
                            {status.releasePage && (
                                <a href={status.releasePage} target="_blank" rel="noreferrer" className="text-[var(--vora-accent-text)] underline">What's new</a>
                            )}
                        </p>
                    ) : (
                        <p>Vora {status.currentVersion} is the latest version.</p>
                    )}
                    {status.failure && <p className="text-[var(--vora-danger-text)]">The update stopped: {status.failure}</p>}
                    {failedAttempt && (
                        <p className="text-[var(--vora-danger-text)]">
                            The update to {attempt.to} on {when(attempt.at)} did not finish. Its log is in {status.updateLogFolder}.
                        </p>
                    )}
                    {attempt?.succeeded && attempt.to === status.currentVersion && (
                        <p>Updated from {attempt.from} on {when(attempt.at)}.</p>
                    )}
                    {status.checkProblem && <p>{status.checkProblem}</p>}
                    {status.checkedAt && <p>Last checked {when(status.checkedAt)}.</p>}
                </div>
            </div>
            <div className="flex shrink-0 flex-wrap gap-2">
                <button type="button" className="vora-button-secondary text-sm" onClick={checkNow} disabled={working || status.updating}>
                    Check now
                </button>
                {status.availableVersion && (
                    <button type="button" className="vora-button-primary text-sm" onClick={applyUpdate} disabled={working || status.updating}>
                        Update to {status.availableVersion}
                    </button>
                )}
            </div>
        </section>
    );
}
