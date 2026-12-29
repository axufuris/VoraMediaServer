import { useEffect, useId, useRef, useState } from 'react';
import type { IptvChannelVM } from '../../../api/Iptv/iptvAdminService';
import type { IptvProgramDto } from '../../../api/Iptv/iptvClientService';
import { useModalEscape } from '../../../hooks/useModalEscape';
import { useFocusReturn, useFocusTrap } from '../../../hooks/useModalFocus';

interface LiveTvRecordModalProps {
    channel: IptvChannelVM;
    program: IptvProgramDto;
    formatTime: (dateStr: string) => string;
    recordRetention: number;
    onChangeRetention: (n: number) => void;
    onRecordEpisode: () => Promise<void> | void;
    onRecordSeries: () => Promise<void> | void;
    onCancel: () => void;
}

export default function LiveTvRecordModal({
    channel,
    program,
    formatTime,
    recordRetention,
    onChangeRetention,
    onRecordEpisode,
    onRecordSeries,
    onCancel,
}: LiveTvRecordModalProps) {
    const cardRef = useRef<HTMLDivElement>(null);
    const episodeRef = useRef<HTMLButtonElement>(null);
    const retentionId = useId();
    const schedulingRef = useRef(false);
    const [scheduling, setScheduling] = useState(false);
    useFocusReturn(true);
    useModalEscape(cardRef, true, onCancel);
    useFocusTrap(cardRef, true);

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

    useEffect(() => {
        episodeRef.current?.focus({ preventScroll: true });
    }, []);

    return (
        <div
            className="pointer-events-auto fixed inset-0 z-[9100] flex items-center justify-center p-4 backdrop-blur-md"
            style={{ background: 'var(--vora-bg-overlay)' }}
        >
            <div
                ref={cardRef}
                role="dialog"
                aria-modal="true"
                aria-label={`Record ${program.title}`}
                className="w-full max-w-md overflow-hidden rounded-2xl p-6"
                style={{
                    background: 'var(--vora-bg-raised)',
                    border: '1px solid var(--vora-border-strong)',
                    boxShadow: 'var(--vora-shadow-overlay)',
                }}
            >
                <h3 className="m-0 text-xl font-semibold" style={{ color: 'var(--vora-text-primary)', letterSpacing: '-0.01em' }}>{program.title}</h3>
                <p className="m-0 mb-6 mt-1 text-sm" style={{ color: 'var(--vora-text-muted)' }}>
                    {channel.name} · {formatTime(program.startTime)} – {formatTime(program.endTime)}
                </p>

                <div className="flex flex-col gap-3">
                    <button
                        ref={episodeRef}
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
                        className="mt-2 rounded-md p-3"
                        style={{ background: 'var(--vora-bg-sunken)', border: '1px solid var(--vora-border-subtle)' }}
                    >
                        <label htmlFor={retentionId} className="mb-2 block text-xs font-semibold uppercase tracking-wider" style={{ color: 'var(--vora-text-muted)' }}>Series retention</label>
                        <div className="flex items-center justify-between gap-2">
                            <span className="text-sm" style={{ color: 'var(--vora-text-primary)' }}>Keep maximum episodes:</span>
                            <select
                                id={retentionId}
                                value={recordRetention}
                                onChange={e => onChangeRetention(parseInt(e.target.value, 10))}
                                className="cursor-pointer rounded-md px-2 py-1 text-sm outline-none"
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
                        onClick={() => void schedule(onRecordSeries)}
                        aria-disabled={scheduling || undefined}
                        className="vora-button-primary vora-focus-fill w-full cursor-pointer aria-disabled:cursor-wait aria-disabled:opacity-60"
                    >
                        Record series
                    </button>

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
