import { type IptvChannelVM } from '../../api/Iptv/iptvAdminService';
import { useRef, useState } from 'react';
import { type IptvProgramDto } from '../../api/Iptv/iptvClientService';
import { parseServerDate } from '../../utils/serverTime';
import { useInertUnderFullPlayer } from '../../hooks/useInertUnderFullPlayer';
import { useModalEscape } from '../../hooks/useModalEscape';
import { useFocusTrap } from '../../hooks/useModalFocus';
import Button from '../Client/Primitives/Button';
import ExpandableText from '../Client/Primitives/ExpandableText';
import { SelectField } from '../Client/Primitives/Field';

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
            className="vora-scrim fixed inset-0 z-[200] flex items-center justify-center p-4 backdrop-blur-md focus-visible:outline-none!"
        >
            <div
                className="vora-panel shadow-[var(--vora-shadow-overlay)] max-h-full w-full max-w-md overflow-y-auto rounded-2xl p-6"
            >
                <h3 className="m-0 text-xl font-semibold" style={{ color: 'var(--vora-text-primary)', letterSpacing: '-0.01em' }}>{program.title}</h3>
                <p className="m-0 mb-6 mt-1 text-sm" style={{ color: 'var(--vora-text-muted)' }}>
                    {channel.name} · {formatTimeRange(program)}
                </p>
                {program.description && (
                    <div className="-mt-3 mb-6">
                        <ExpandableText
                            text={program.description}
                            lines={4}
                            className="text-sm leading-relaxed"
                            style={{ color: 'var(--vora-text-secondary)' }}
                        />
                    </div>
                )}

                <div className="flex flex-col gap-3">
                    <Button variant="primary"
                        type="button"
                        onClick={onPlay}
                        className="w-full"
                    >
                        <svg width="18" height="18" viewBox="0 0 24 24" fill="currentColor"><polygon points="5 3 19 12 5 21 5 3" /></svg>
                        Play channel
                    </Button>

                    {canRemind && (
                        <Button variant="secondary"
                            type="button"
                            onClick={onToggleReminder}
                            aria-pressed={reminderSet}
                            className="w-full"
                        >
                            <svg width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true"><path d="M18 8a6 6 0 0 0-12 0c0 7-3 9-3 9h18s-3-2-3-9" /><path d="M13.73 21a2 2 0 0 1-3.46 0" /></svg>
                            {reminderSet ? 'Cancel reminder' : 'Remind me'}
                        </Button>
                    )}

                    {canRecord && (
                        <>
                            <Button variant="danger" size="md"
                                type="button"
                                onClick={() => void schedule(onRecordEpisode)}
                                aria-disabled={scheduling || undefined}
                                data-filled="true"
                                data-tone="danger"
                                className="w-full"
                            >
                                <span className="h-2.5 w-2.5 rounded-full bg-current" />
                                Record this episode
                            </Button>

                            <div
                                className="mt-1 rounded-md p-3"
                                style={{ background: 'var(--vora-bg-sunken)', border: '1px solid var(--vora-border-subtle)' }}
                            >
                                <label className="mb-2 block text-xs font-semibold uppercase tracking-wider" style={{ color: 'var(--vora-text-muted)' }}>Series retention</label>
                                <div className="flex items-center justify-between gap-2">
                                    <span className="text-sm" style={{ color: 'var(--vora-text-primary)' }}>Keep maximum episodes:</span>
                                    <SelectField fieldSize="sm"
                                        id="retention-select"
                                        defaultValue="0"
                                    >
                                        <option value="0">All</option>
                                        <option value="5">Latest 5</option>
                                        <option value="10">Latest 10</option>
                                        <option value="20">Latest 20</option>
                                    </SelectField>
                                </div>
                            </div>

                            <Button variant="secondary"
                                type="button"
                                onClick={() => {
                                    const retention = parseInt((document.getElementById('retention-select') as HTMLSelectElement).value, 10);
                                    void schedule(() => onRecordSeries(retention));
                                }}
                                aria-disabled={scheduling || undefined}
                                data-tone="accent"
                                className="w-full"
                            >
                                Record series
                            </Button>
                        </>
                    )}

                    <Button variant="secondary"
                        type="button"
                        onClick={onCancel}
                        className="mt-1 w-full"
                    >
                        Cancel
                    </Button>
                </div>
            </div>
        </div>
    );
}
