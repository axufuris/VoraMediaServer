import { useEffect, useState } from 'react';
import { useSleepTimer, type SleepTimer } from '../../../contexts/useSleepTimer';
import { endOfTrackLabel, type SleepTimerUnit } from './sleepTimerLabels';

const formatTimeLeft = (ms: number): string => {
    const seconds = Math.max(0, Math.ceil(ms / 1000));
    return `${Math.floor(seconds / 60)}:${String(seconds % 60).padStart(2, '0')}`;
};

function Countdown({ endsAt }: { endsAt: number }) {
    const [now, setNow] = useState(() => Date.now());

    useEffect(() => {
        let handle = 0;
        const schedule = () => {
            const left = endsAt - Date.now();
            if (left <= 0) return;
            handle = window.setTimeout(() => {
                setNow(Date.now());
                schedule();
            }, left % 1000 || 1000);
        };
        schedule();
        return () => window.clearTimeout(handle);
    }, [endsAt]);

    return <>{formatTimeLeft(endsAt - now)}</>;
}

export function SleepTimeLeft({ endsAt }: { endsAt: number }) {
    return <Countdown key={endsAt} endsAt={endsAt} />;
}

const moonIcon = (size: number) => (
    <svg width={size} height={size} viewBox="0 0 24 24" fill="currentColor" aria-hidden="true"><path d="M21 12.79A9 9 0 1111.21 3a7 7 0 009.79 9.79z" /></svg>
);

interface SleepTimerChipProps {
    unit: SleepTimerUnit;
    onOpen: () => void;
}

export function SleepTimerChip({ unit, onOpen }: SleepTimerChipProps) {
    const { sleepTimer } = useSleepTimer();
    if (!sleepTimer) return null;
    return (
        <button
            type="button"
            onClick={onOpen}
            title="Sleep timer: open the audio settings"
            data-active="true"
            className="vora-pill vora-focus-fill inline-flex h-7 shrink-0 cursor-pointer items-center gap-1.5 whitespace-nowrap rounded-full px-3 text-xs font-semibold normal-case tracking-normal"
        >
            {moonIcon(12)}
            <SleepTimerText timer={sleepTimer} unit={unit} />
        </button>
    );
}

function SleepTimerText({ timer, unit }: { timer: SleepTimer; unit: SleepTimerUnit }) {
    if (timer.kind === 'endOfTrack') return <span>{endOfTrackLabel(unit)}</span>;
    return <span><span className="max-md:hidden">Sleep in</span> <SleepTimeLeft endsAt={timer.endsAt} /></span>;
}

export function SleepTimerBadge({ unit }: { unit: SleepTimerUnit }) {
    const { sleepTimer } = useSleepTimer();
    if (!sleepTimer) return null;
    return (
        <span
            role="timer"
            aria-label="Sleep timer"
            className="inline-flex shrink-0 items-center gap-1 whitespace-nowrap rounded-full px-2 py-0.5 text-[10px] font-semibold"
            style={{ background: 'var(--vora-accent-soft)', border: '1px solid var(--vora-accent-soft-hover)', color: 'var(--vora-accent-text)' }}
        >
            {moonIcon(10)}
            {sleepTimer.kind === 'endOfTrack' ? endOfTrackLabel(unit) : <SleepTimeLeft endsAt={sleepTimer.endsAt} />}
        </span>
    );
}
