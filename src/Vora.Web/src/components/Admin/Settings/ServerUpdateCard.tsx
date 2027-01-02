import { useCallback, useEffect, useState } from 'react';
import {
    serverUpdateService,
    type AutomaticUpdateSettings,
    type AutomaticUpdateVM,
    type ServerUpdateApplyVM,
    type ServerUpdateStatusVM,
} from '../../../api/System/serverUpdateService';
import { useSignalREvent } from '../../../hooks/useSignalREvent';
import { useDialog } from '../../../dialogs';
import { errorDetail } from '../../../utils/apiError';
import Button from '../../Client/Primitives/Button';
import { TextField } from '../../Client/Primitives/Field';
import Checkbox from '../Primitives/Checkbox';
import ScheduleZoneNote from '../Primitives/ScheduleZoneNote';

function plural(count: number, one: string, many: string): string {
    return `${count} ${count === 1 ? one : many}`;
}

function busyMessage(answer: ServerUpdateApplyVM): string {
    const parts = [
        answer.activeStreams > 0 ? plural(answer.activeStreams, 'stream is playing', 'streams are playing') : null,
        answer.liveTvSessions > 0 ? plural(answer.liveTvSessions, 'Live TV session is open', 'Live TV sessions are open') : null,
        answer.recordings > 0 ? plural(answer.recordings, 'recording is running', 'recordings are running') : null,
        answer.runningTasks > 0 ? plural(answer.runningTasks, 'task is running', 'tasks are running') : null,
    ].filter((part): part is string => part !== null);
    return `${parts.join(', ')}. Updating stops them while Vora restarts, which takes a few minutes. Update now?`;
}

function when(iso: string): string {
    return new Date(iso).toLocaleString();
}

function settingsOf(automatic: AutomaticUpdateVM): AutomaticUpdateSettings {
    return { enabled: automatic.enabled, windowStart: automatic.windowStart, windowEnd: automatic.windowEnd };
}

function AutomaticAttempt({ automatic }: { automatic: AutomaticUpdateVM }) {
    const attempt = automatic.lastAttempt;
    if (!attempt) return null;
    if (attempt.outcome === 'Installed') {
        return <p>Vora {attempt.version} was installed automatically on {when(attempt.at)}.</p>;
    }
    if (attempt.outcome === 'Installing') {
        return <p>Installing Vora {attempt.version} automatically, started {when(attempt.at)}.</p>;
    }
    const reason = attempt.failure ? `: ${attempt.failure.replace(/\.$/, '')}.` : '.';
    return (
        <p className="text-[var(--vora-danger-text)]">
            The automatic update to {attempt.version} on {when(attempt.at)} did not finish{reason} It is not tried again
            automatically; Update tries it now.
        </p>
    );
}

interface AutomaticUpdatesProps {
    status: ServerUpdateStatusVM;
    serverId?: string;
    onSaved: (status: ServerUpdateStatusVM) => void;
}

function AutomaticUpdates({ status, serverId, onSaved }: AutomaticUpdatesProps) {
    const dialog = useDialog();
    const saved = settingsOf(status.automatic);
    const [draft, setDraft] = useState<AutomaticUpdateSettings>(saved);
    const [saving, setSaving] = useState(false);

    const changed = draft.enabled !== saved.enabled || draft.windowStart !== saved.windowStart || draft.windowEnd !== saved.windowEnd;
    const emptyWindow = draft.windowStart === draft.windowEnd;
    const incomplete = !draft.windowStart || !draft.windowEnd;

    const save = async () => {
        setSaving(true);
        try {
            const answer = await serverUpdateService.saveAutomatic(draft, serverId);
            if (answer) onSaved(answer);
        } catch (err) {
            await dialog.alert({ title: 'Automatic updates were not saved', message: errorDetail(err, 'The server refused the settings') });
        } finally {
            setSaving(false);
        }
    };

    return (
        <div className="mt-5 border-t border-[var(--vora-border-subtle)] pt-4">
            <label className="flex cursor-pointer select-none items-center gap-3">
                <Checkbox
                    checked={draft.enabled}
                    onChange={e => setDraft({ ...draft, enabled: e.target.checked })}
                />
                <span className="text-sm text-[var(--vora-text-primary)]">Install updates automatically</span>
            </label>
            <div className="mt-3 flex flex-wrap items-end gap-3 pl-7">
                <div>
                    <label htmlFor="automatic-update-start" className="mb-1.5 block text-xs font-bold uppercase tracking-widest text-[var(--vora-text-muted)]">
                        Between
                    </label>
                    <TextField
                        id="automatic-update-start"
                        type="time"
                        value={draft.windowStart}
                        onChange={e => setDraft({ ...draft, windowStart: e.target.value })}
                        disabled={!draft.enabled}
                        className="w-auto"
                    />
                </div>
                <div>
                    <label htmlFor="automatic-update-end" className="mb-1.5 block text-xs font-bold uppercase tracking-widest text-[var(--vora-text-muted)]">
                        And
                    </label>
                    <TextField
                        id="automatic-update-end"
                        type="time"
                        value={draft.windowEnd}
                        onChange={e => setDraft({ ...draft, windowEnd: e.target.value })}
                        disabled={!draft.enabled}
                        className="w-auto"
                    />
                </div>
                {changed && (
                    <Button type="button" variant="primary" onClick={save} disabled={saving || emptyWindow || incomplete}>
                        Save
                    </Button>
                )}
            </div>
            <div className="mt-2 max-w-2xl space-y-1 pl-7 text-xs text-[var(--vora-text-muted)]">
                {emptyWindow && <p className="text-[var(--vora-danger-text)]">The window cannot start and end at the same time.</p>}
                {status.automatic.enabled ? (
                    <p>
                        Installs automatically between {status.automatic.windowStart} and {status.automatic.windowEnd} when nothing is
                        playing or recording.
                    </p>
                ) : (
                    <p>
                        Times are in your time zone. Vora waits while anything plays, records or runs, and saves the same copy of
                        the database and backup as Update.
                    </p>
                )}
                <ScheduleZoneNote setIn={status.automatic.timeZone} />
                <AutomaticAttempt automatic={status.automatic} />
            </div>
        </div>
    );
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
    const automatic = status.automatic;
    const automaticKey = `${automatic.enabled}|${automatic.windowStart}|${automatic.windowEnd}`;

    return (
        <section aria-labelledby="server-update-card-heading" className="vora-card mb-6 p-5">
            <div className="flex flex-wrap items-start justify-between gap-4">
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
                    <Button type="button" onClick={checkNow} disabled={working || status.updating}>
                        Check now
                    </Button>
                    {status.availableVersion && (
                        <Button type="button" variant="primary" onClick={applyUpdate} disabled={working || status.updating}>
                            Update to {status.availableVersion}
                        </Button>
                    )}
                </div>
            </div>
            <AutomaticUpdates key={automaticKey} status={status} serverId={serverId} onSaved={setStatus} />
        </section>
    );
}
