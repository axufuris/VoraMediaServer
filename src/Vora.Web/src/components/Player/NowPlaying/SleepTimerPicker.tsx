import { useEffect, useRef, type FocusEvent } from 'react';
import { SLEEP_TIMER_MINUTES, useSleepTimer } from '../../../contexts/useSleepTimer';
import { SleepTimeLeft } from './SleepTimerChip';
import { afterUnitLabel, endOfCurrentUnitLabel, type SleepTimerUnit } from './sleepTimerLabels';
import Button from '../../Client/Primitives/Button';
import Chip from '../../Client/Primitives/Chip';

interface SleepTimerPickerProps {
    offerEndOfTrack?: boolean;
    unit?: SleepTimerUnit;
}

export default function SleepTimerPicker({ offerEndOfTrack = true, unit }: SleepTimerPickerProps) {
    const { sleepTimer, lastMinutes, startSleepTimer, cancelSleepTimer } = useSleepTimer();
    const groupRef = useRef<HTMLDivElement>(null);
    const holdsFocusRef = useRef(false);
    const running = sleepTimer !== null;

    useEffect(() => {
        const group = groupRef.current;
        if (!group || !holdsFocusRef.current) return;
        const focused = document.activeElement;
        if (focused && focused !== document.body) return;
        const target = running
            ? group.querySelector<HTMLElement>('[data-sleep-cancel]')
            : group.querySelector<HTMLElement>('[data-sleep-last="true"]') ?? group.querySelector<HTMLElement>('button');
        target?.focus();
    }, [running]);

    const onBlur = (e: FocusEvent<HTMLDivElement>) => {
        const group = e.currentTarget;
        const left = e.target;
        if (e.relatedTarget instanceof Node) {
            if (!group.contains(e.relatedTarget)) holdsFocusRef.current = false;
            return;
        }
        queueMicrotask(() => {
            if (left.isConnected && !group.contains(document.activeElement)) holdsFocusRef.current = false;
        });
    };

    return (
        <div ref={groupRef} role="group" aria-label="Sleep timer" onFocus={() => { holdsFocusRef.current = true; }} onBlur={onBlur}>
            <div className="mb-1.5 text-xs font-semibold uppercase tracking-wider" style={{ color: 'var(--vora-text-muted)' }}>Sleep timer</div>
            {sleepTimer ? (
                <div
                    className="flex items-center gap-3 rounded-lg px-3 py-2.5"
                    style={{ background: 'var(--vora-accent-soft)', border: '1px solid var(--vora-accent-soft-hover)' }}
                >
                    <span className="min-w-0 flex-1 text-sm font-semibold" style={{ color: 'var(--vora-accent-text)' }}>
                        {sleepTimer.kind === 'endOfTrack' ? afterUnitLabel(unit) : <>Sleep in <SleepTimeLeft endsAt={sleepTimer.endsAt} /></>}
                    </span>
                    <Button variant="secondary" size="xs"
                        type="button"
                        data-sleep-cancel=""
                        aria-label="Cancel the sleep timer"
                        onClick={cancelSleepTimer}
                        className="shrink-0"
                    >
                        Cancel
                    </Button>
                </div>
            ) : (
                <>
                    <p className="mb-2 text-[10px]" style={{ color: 'var(--vora-text-muted)' }}>Stop playback after the picked duration.</p>
                    <div className="grid grid-cols-6 gap-1.5">
                        {SLEEP_TIMER_MINUTES.map(minutes => (
                            <Chip size="tile" selected={minutes === lastMinutes}
                                key={minutes}
                                type="button"
                                data-sleep-last={minutes === lastMinutes}
                                onClick={() => startSleepTimer(minutes)}
                            >
                                {minutes}m
                                <span className="sr-only">{`, ${minutes} minutes${minutes === lastMinutes ? ', last used' : ''}`}</span>
                            </Chip>
                        ))}
                    </div>
                    {offerEndOfTrack && (
                        <Chip size="tile"
                            type="button"
                            onClick={() => startSleepTimer('endOfTrack')}
                            className="mt-1.5 w-full"
                        >
                            {endOfCurrentUnitLabel(unit)}
                        </Chip>
                    )}
                </>
            )}
        </div>
    );
}
