import { type IptvChannelVM } from '../../api/Iptv/iptvAdminService';
import { useRef, useState } from 'react';
import { type IptvProgramDto } from '../../api/Iptv/iptvClientService';
import { parseServerDate } from '../../utils/serverTime';
import { useInertUnderFullPlayer } from '../../hooks/useInertUnderFullPlayer';
import { useModalEscape } from '../../hooks/useModalEscape';
import { useFocusTrap } from '../../hooks/useModalFocus';

interface GuideProgramModalProps {
    channel: IptvChannelVM;
    program: IptvProgramDto;
    canRecord: boolean;
    formatTimeRange: (program: IptvProgramDto) => string;
    onPlay: () => void;
    onRecordEpisode: () => Promise<void> | void;
    onRecordSeries: (retention: number) => Promise<void> | void;
    onCancel: () => void;
    reminderSet?: boolean;
    onToggleReminder?: () => void;
}

export default function GuideProgramModal({
    channel,
    program,
    canRecord,
    formatTimeRange,
    onPlay,
    onRecordEpisode,
    onRecordSeries,
    onCancel,
    reminderSet = false,
    onToggleReminder,
}: GuideProgramModalProps) {
    const [openedAt] = useState(() => Date.now());
    const canRemind = !!onToggleReminder && (parseServerDate(program.startTime)?.getTime() ?? 0) > openedAt;
    const dialogRef = useRef<HTMLDivElement>(null);
    const schedulingRef = useRef(false);
    const [scheduling, setScheduling] = useState(false);
    useInertUnderFullPlayer(dialogRef, dialogRef);
    useModalEscape(dialogRef, true, onCancel);
    useFocusTrap(dialogRef, true);

    const schedule = async (record: () => Promise<void> | void) => {
        if (schedulingRef.current) return;
        schedulingRef.current = true;
        setScheduling(true);
        try {
            await record();
        } finally {
            schedulingRef.current = false;
            setScheduling(false);
        }
    };

    return (
        <div
            ref={dialogRef}
            role="dialog"
            aria-modal="true"
            aria-label={program.title}
            className="fixed inset-0 z-[200] flex items-center justify-center p-4 backdrop-blur-md focus-visible:outline-none!"
            style={{ background: 'var(--vora-bg-overlay)' }}
        >
            <div
                className="w-full max-w-md overflow-hidden rounded-2xl p-6"
                style={{
                    background: 'var(--vora-bg-raised)',
                    border: '1px solid var(--vora-border-strong)',
                    boxShadow: 'var(--vora-shadow-overlay)',
                }}
            >
                <h3 className="m-0 text-xl font-semibold" style={{ color: 'var(--vora-text-primary)', letterSpacing: '-0.01em' }}>{program.title}</h3>
                <p className="m-0 mb-6 mt-1 text-sm" style={{ color: 'var(--vora-text-muted)' }}>
                    {channel.name} · {formatTimeRange(program)}
                </p>

                <div className="flex flex-col gap-3">
                    <button
                        type="button"
                        onClick={onPlay}
                        className="vora-button-primary vora-focus-fill flex w-full cursor-pointer items-center justify-center gap-2"
                    >
                        <svg width="18" height="18" viewBox="0 0 24 24" fill="currentColor"><polygon points="5 3 19 12 5 21 5 3" /></svg>
                        Play channel
                    </button>

                    {canRemind && (
                        <button
                            type="button"
                            onClick={onToggleReminder}
                            aria-pressed={reminderSet}
                            className="vora-button-secondary vora-focus-fill flex w-full cursor-pointer items-center justify-center gap-2"
                        >
                            <svg width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true"><path d="M18 8a6 6 0 0 0-12 0c0 7-3 9-3 9h18s-3-2-3-9" /><path d="M13.73 21a2 2 0 0 1-3.46 0" /></svg>
                            {reminderSet ? 'Cancel reminder' : 'Remind me'}
                        </button>
                    )}

                    {canRecord && (
                        <>
                            <button
                                type="button"
                                onClick={() => void schedule(onRecordEpisode)}
                                aria-disabled={scheduling || undefined}
                                data-filled="true"
                                data-tone="danger"
                                className="vora-focus-fill flex w-full cursor-pointer items-center justify-center gap-2 rounded-md border border-[var(--vora-danger-500)] bg-[var(--vora-danger-500)] py-3 text-sm font-semibold text-[var(--vora-text-primary)] transition-colors aria-disabled:cursor-wait aria-disabled:opacity-60"
                            >
                                <span className="h-2.5 w-2.5 rounded-full bg-current" />
                                Record this episode
                            </button>

                            <div
                                className="mt-1 rounded-md p-3"
                                style={{ background: 'var(--vora-bg-sunken)', border: '1px solid var(--vora-border-subtle)' }}
                            >
                                <label className="mb-2 block text-xs font-semibold uppercase tracking-wider" style={{ color: 'var(--vora-text-muted)' }}>Series retention</label>
                                <div className="flex items-center justify-between gap-2">
                                    <span className="text-sm" style={{ color: 'var(--vora-text-primary)' }}>Keep maximum episodes:</span>
                                    <select
                                        id="retention-select"
                                        className="cursor-pointer rounded-md px-2 py-1 text-sm outline-none"
                                        defaultValue="0"
                                        style={{ background: 'var(--vora-bg-raised)', border: '1px solid var(--vora-border-subtle)', color: 'var(--vora-text-primary)' }}
                                    >
                                        <option value="0">All</option>
                                        <option value="5">Latest 5</option>
                                        <option value="10">Latest 10</option>
                                        <option value="20">Latest 20</option>
                                    </select>
                                </div>
                            </div>

                            <button
                                type="button"
                                onClick={() => {
                                    const retention = parseInt((document.getElementById('retention-select') as HTMLSelectElement).value, 10);
                                    void schedule(() => onRecordSeries(retention));
                                }}
                                aria-disabled={scheduling || undefined}
                                data-tone="accent"
                                className="vora-button-secondary vora-focus-fill flex w-full cursor-pointer items-center justify-center gap-2 aria-disabled:cursor-wait aria-disabled:opacity-60"
                            >
                                Record series
                            </button>
                        </>
                    )}

                    <button
                        type="button"
                        onClick={onCancel}
                        className="vora-button-secondary vora-focus-fill mt-1 w-full cursor-pointer"
                    >
                        Cancel
                    </button>
                </div>
            </div>
        </div>
    );
}
