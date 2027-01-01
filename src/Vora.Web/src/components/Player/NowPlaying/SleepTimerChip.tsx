import { useEffect, useLayoutEffect, useRef, useState } from 'react';
import { useSleepTimer, type SleepTimer } from '../../../contexts/useSleepTimer';
import { endOfUnitLabel, type SleepTimerUnit } from './sleepTimerLabels';
import Chip from '../../Client/Primitives/Chip';

const formatTimeLeft = (ms: number): string => {
    const seconds = Math.max(0, Math.floor(ms / 1000));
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
            }, (left % 1000) + 1);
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
    <svg width={size} height={size} viewBox="0 0 24 24" fill="currentColor" aria-hidden="true" className="shrink-0"><path d="M21 12.79A9 9 0 1111.21 3a7 7 0 009.79 9.79z" /></svg>
);

interface SleepTimerChipProps {
    onOpen: () => void;
    onRemovedWithFocus?: () => void;
    panelId?: string;
    panelOpen?: boolean;
    unit?: SleepTimerUnit;
}

export function SleepTimerChip({ onOpen, onRemovedWithFocus, panelId, panelOpen, unit }: SleepTimerChipProps) {
    const { sleepTimer } = useSleepTimer();
    if (!sleepTimer) return null;
    return <SleepTimerChipButton timer={sleepTimer} onOpen={onOpen} onRemovedWithFocus={onRemovedWithFocus} panelId={panelId} panelOpen={panelOpen} unit={unit} />;
}

interface SleepTimerChipButtonProps extends SleepTimerChipProps {
    timer: SleepTimer;
}

function SleepTimerChipButton({ timer, onOpen, onRemovedWithFocus, panelId, panelOpen = false, unit }: SleepTimerChipButtonProps) {
    const buttonRef = useRef<HTMLButtonElement>(null);

    useLayoutEffect(() => {
        const button = buttonRef.current;
        return () => {
            if (button && document.activeElement === button) onRemovedWithFocus?.();
        };
    }, [onRemovedWithFocus]);

    return (
        <Chip
            ref={buttonRef}
            type="button"
            onClick={onOpen}
            title="Sleep timer: open the audio settings"
            aria-haspopup="dialog"
            aria-expanded={panelOpen}
            aria-controls={panelId}
            selected
            data-sleep-timer-chip=""
            className="h-7 max-w-full shrink-0 overflow-hidden normal-case max-md:px-2"
        >
            {moonIcon(12)}
            <SleepTimerText timer={timer} unit={unit} />
        </Chip>
    );
}

function SleepTimerText({ timer, unit }: { timer: SleepTimer; unit?: SleepTimerUnit }) {
    if (timer.kind === 'endOfTrack') return <><span className="sr-only">Sleep timer</span> <span>{endOfUnitLabel(unit)}</span></>;
    return <span>Sleep in <SleepTimeLeft endsAt={timer.endsAt} /></span>;
}

export function SleepTimerBadge({ unit }: { unit?: SleepTimerUnit }) {
    const { sleepTimer } = useSleepTimer();
    if (!sleepTimer) return null;
    return (
        <span
            role="timer"
            className="inline-flex shrink-0 items-center gap-1 whitespace-nowrap rounded-full px-2 py-0.5 text-[10px] font-semibold max-md:gap-0.5 max-md:px-1.5"
            style={{ background: 'var(--vora-accent-soft)', border: '1px solid var(--vora-accent-soft-hover)', color: 'var(--vora-accent-text)' }}
        >
            {moonIcon(10)}
            <span className="sr-only">Sleep timer </span>
            {sleepTimer.kind === 'endOfTrack' ? endOfUnitLabel(unit) : <SleepTimeLeft endsAt={sleepTimer.endsAt} />}
        </span>
    );
}
