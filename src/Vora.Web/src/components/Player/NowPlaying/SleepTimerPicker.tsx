import { useEffect, useState } from 'react';
import { SLEEP_TIMER_MINUTES, useSleepTimer, type SleepTimer } from '../../../contexts/useSleepTimer';

const optionClass = 'vora-pill cursor-pointer rounded-md px-1 py-2 text-xs font-medium';

function statusOf(timer: SleepTimer | null, now: number): string {
    if (!timer) return 'Off';
    if (timer.kind === 'endOfTrack') return 'End of track';
    const minutesLeft = Math.min(timer.minutes, Math.ceil((timer.endsAt - now) / 60_000));
    return minutesLeft <= 1 ? 'Under 1 min left' : `${minutesLeft} min left`;
}

export default function SleepTimerPicker() {
    const { sleepTimer, startSleepTimer, cancelSleepTimer } = useSleepTimer();
    const [now, setNow] = useState(() => Date.now());
    const counting = sleepTimer?.kind === 'duration';

    useEffect(() => {
        if (!counting) return;
        const interval = window.setInterval(() => setNow(Date.now()), 1000);
        return () => window.clearInterval(interval);
    }, [counting]);

    const pickedMinutes = sleepTimer?.kind === 'duration' ? sleepTimer.minutes : null;
    const atTrackEnd = sleepTimer?.kind === 'endOfTrack';

    return (
        <div role="group" aria-label="Sleep timer">
            <div className="mb-1.5 text-xs font-semibold uppercase tracking-wider" style={{ color: 'var(--vora-text-muted)' }}>Sleep timer: {statusOf(sleepTimer, now)}</div>
            <div className="grid grid-cols-6 gap-1.5">
                {SLEEP_TIMER_MINUTES.map(minutes => (
                    <button
                        key={minutes}
                        type="button"
                        aria-label={`${minutes} minutes`}
                        aria-pressed={pickedMinutes === minutes}
                        data-active={pickedMinutes === minutes}
                        onClick={() => pickedMinutes === minutes ? cancelSleepTimer() : startSleepTimer(minutes)}
                        className={optionClass}
                    >
                        {minutes}m
                    </button>
                ))}
            </div>
            <button
                type="button"
                aria-pressed={atTrackEnd}
                data-active={atTrackEnd}
                onClick={() => atTrackEnd ? cancelSleepTimer() : startSleepTimer('endOfTrack')}
                className={`${optionClass} mt-1.5 w-full`}
            >
                End of current track
            </button>
            <p className="mt-1.5 text-[10px]" style={{ color: 'var(--vora-text-muted)' }}>Pauses the music after the time you pick. Press it again to turn it off.</p>
        </div>
    );
}
