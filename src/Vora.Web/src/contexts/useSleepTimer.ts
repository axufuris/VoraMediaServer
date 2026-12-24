import { createContext, useCallback, useContext, useEffect, useMemo, useRef, useState } from 'react';

export const SLEEP_TIMER_MINUTES = [5, 15, 30, 45, 60, 90] as const;
export const SLEEP_TIMER_RETRY_MS = 500;

export type SleepTimerChoice = number | 'endOfTrack';

export type SleepTimer =
    | { kind: 'duration'; minutes: number; endsAt: number }
    | { kind: 'endOfTrack' };

export interface SleepTimerContextType {
    sleepTimer: SleepTimer | null;
    startSleepTimer: (choice: SleepTimerChoice) => void;
    cancelSleepTimer: () => void;
}

export const SleepTimerContext = createContext<SleepTimerContextType | undefined>(undefined);

export const useSleepTimer = (): SleepTimerContextType => {
    const context = useContext(SleepTimerContext);
    if (!context) throw new Error('useSleepTimer must be used within a PlayerProvider');
    return context;
};

interface Args {
    isMusic: boolean;
    stopPlayback: () => boolean;
}

export function useSleepTimerState({ isMusic, stopPlayback }: Args) {
    const [sleepTimer, setSleepTimer] = useState<SleepTimer | null>(null);
    const stopsAtTrackEndRef = useRef(false);
    useEffect(() => { stopsAtTrackEndRef.current = sleepTimer?.kind === 'endOfTrack'; }, [sleepTimer]);

    const startSleepTimer = useCallback((choice: SleepTimerChoice) => {
        setSleepTimer(choice === 'endOfTrack'
            ? { kind: 'endOfTrack' }
            : { kind: 'duration', minutes: choice, endsAt: Date.now() + choice * 60_000 });
    }, []);
    const cancelSleepTimer = useCallback(() => setSleepTimer(null), []);

    if (!isMusic && sleepTimer) setSleepTimer(null);

    useEffect(() => {
        if (sleepTimer?.kind !== 'duration') return;
        let handle = 0;
        const stopOrRetry = () => {
            if (stopPlayback()) setSleepTimer(null);
            else handle = window.setTimeout(stopOrRetry, SLEEP_TIMER_RETRY_MS);
        };
        handle = window.setTimeout(stopOrRetry, Math.max(0, sleepTimer.endsAt - Date.now()));
        return () => window.clearTimeout(handle);
    }, [sleepTimer, stopPlayback]);

    const context = useMemo<SleepTimerContextType>(
        () => ({ sleepTimer, startSleepTimer, cancelSleepTimer }),
        [sleepTimer, startSleepTimer, cancelSleepTimer],
    );

    return { context, stopsAtTrackEnd: sleepTimer?.kind === 'endOfTrack', stopsAtTrackEndRef, cancelSleepTimer };
}
