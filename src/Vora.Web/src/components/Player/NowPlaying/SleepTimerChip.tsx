import { useEffect, useState } from 'react';
import { useSleepTimer, type SleepTimer } from '../../../contexts/useSleepTimer';
import { END_OF_TRACK_LABEL } from './sleepTimerLabels';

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
    onOpen: () => void;
}

export function SleepTimerChip({ onOpen }: SleepTimerChipProps) {
    const { sleepTimer } = useSleepTimer();
    if (!sleepTimer) return null;
    return (
        <button
            type="button"
            onClick={onOpen}
            title="Sleep timer: open the audio settings"
            data-active="true"
            className="vora-pill vora-focus-fill inline-flex h-7 min-w-0 max-w-full cursor-pointer items-center gap-1.5 overflow-hidden whitespace-nowrap rounded-full px-3 text-xs font-semibold normal-case tracking-normal max-md:px-2"
        >
            {moonIcon(12)}
            <SleepTimerText timer={sleepTimer} />
        </button>
    );
}

function SleepTimerText({ timer }: { timer: SleepTimer }) {
    if (timer.kind === 'endOfTrack') return <span>{END_OF_TRACK_LABEL}</span>;
    return <span>Sleep in <SleepTimeLeft endsAt={timer.endsAt} /></span>;
}

export function SleepTimerBadge() {
    const { sleepTimer } = useSleepTimer();
    if (!sleepTimer) return null;
    return (
        <span
            role="timer"
            className="inline-flex shrink-0 items-center gap-1 whitespace-nowrap rounded-full px-2 py-0.5 text-[10px] font-semibold"
            style={{ background: 'var(--vora-accent-soft)', border: '1px solid var(--vora-accent-soft-hover)', color: 'var(--vora-accent-text)' }}
        >
            {moonIcon(10)}
            <span className="sr-only">Sleep timer </span>
            {sleepTimer.kind === 'endOfTrack' ? END_OF_TRACK_LABEL : <SleepTimeLeft endsAt={sleepTimer.endsAt} />}
        </span>
    );
}
