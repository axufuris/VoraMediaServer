import { createContext, useCallback, useContext, useEffect, useMemo, useRef, useState } from 'react';
import { sleepTimerStore } from '../utils/audioQuality';

export const SLEEP_TIMER_MINUTES = [5, 15, 30, 45, 60, 90] as const;
export const SLEEP_FADE_MS = 10_000;
export const SLEEP_FADE_STEPS = 40;
export const SLEEP_WAIT_FOR_NEXT_MS = 60_000;

const SLEEP_CONTEXTS = new Set(['Music', 'Podcast', 'LiveRadio']);

export const takesSleepTimer = (playbackContextType: string | undefined): boolean =>
    playbackContextType !== undefined && SLEEP_CONTEXTS.has(playbackContextType);

export type SleepTimerChoice = number | 'endOfTrack';

export type SleepTimer =
    | { kind: 'duration'; minutes: number; endsAt: number }
    | { kind: 'endOfTrack' };

export interface SleepTimerContextType {
    sleepTimer: SleepTimer | null;
    lastMinutes: number;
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
    active: boolean;
    isRunning: () => boolean;
    wantsToPlay: () => boolean;
    pause: () => void;
    setLevel: (level: number) => void;
}

export function useSleepTimerState({ active, isRunning, wantsToPlay, pause, setLevel }: Args) {
    const [sleepTimer, setSleepTimer] = useState<SleepTimer | null>(null);
    const [lastMinutes, setLastMinutes] = useState(() => sleepTimerStore.get());
    const stopsAtTrackEndRef = useRef(false);
    useEffect(() => { stopsAtTrackEndRef.current = sleepTimer?.kind === 'endOfTrack'; }, [sleepTimer]);

    const fadeRef = useRef<number | null>(null);
    const waitRef = useRef<number | null>(null);
    const levelRef = useRef(1);

    const applyLevel = useCallback((level: number) => {
        levelRef.current = level;
        setLevel(level);
    }, [setLevel]);

    const stopFade = useCallback(() => {
        if (fadeRef.current === null) return;
        window.clearInterval(fadeRef.current);
        fadeRef.current = null;
    }, []);

    const stopActivity = useCallback(() => {
        stopFade();
        if (waitRef.current !== null) {
            window.clearTimeout(waitRef.current);
            waitRef.current = null;
        }
        if (levelRef.current !== 1) applyLevel(1);
    }, [stopFade, applyLevel]);

    const finish = useCallback(() => {
        stopActivity();
        setSleepTimer(null);
    }, [stopActivity]);

    const stopPlayback = useCallback(() => {
        stopFade();
        if (isRunning()) {
            pause();
            finish();
            return;
        }
        if (!wantsToPlay()) {
            finish();
            return;
        }
        applyLevel(0);
        if (waitRef.current === null) waitRef.current = window.setTimeout(finish, SLEEP_WAIT_FOR_NEXT_MS);
    }, [stopFade, isRunning, pause, finish, wantsToPlay, applyLevel]);

    const fadeOut = useCallback(() => {
        if (fadeRef.current !== null || waitRef.current !== null) return;
        if (!isRunning()) {
            stopPlayback();
            return;
        }
        let step = 0;
        fadeRef.current = window.setInterval(() => {
            step += 1;
            if (step >= SLEEP_FADE_STEPS) {
                stopPlayback();
                return;
            }
            applyLevel(1 - step / SLEEP_FADE_STEPS);
        }, SLEEP_FADE_MS / SLEEP_FADE_STEPS);
    }, [isRunning, stopPlayback, applyLevel]);

    const notifyPlaybackStarted = useCallback(() => {
        if (waitRef.current === null) return;
        pause();
        finish();
    }, [pause, finish]);

    const startSleepTimer = useCallback((choice: SleepTimerChoice) => {
        stopActivity();
        if (choice === 'endOfTrack') {
            setSleepTimer({ kind: 'endOfTrack' });
            return;
        }
        sleepTimerStore.set(choice);
        setLastMinutes(sleepTimerStore.get());
        setSleepTimer({ kind: 'duration', minutes: choice, endsAt: Date.now() + choice * 60_000 });
    }, [stopActivity]);

    if (!active && sleepTimer) setSleepTimer(null);

    useEffect(() => {
        if (!active) stopActivity();
    }, [active, stopActivity]);

    useEffect(() => stopActivity, [stopActivity]);

    useEffect(() => {
        if (sleepTimer?.kind !== 'duration') return;
        const handle = window.setTimeout(fadeOut, Math.max(0, sleepTimer.endsAt - Date.now()));
        return () => window.clearTimeout(handle);
    }, [sleepTimer, fadeOut]);

    const context = useMemo<SleepTimerContextType>(
        () => ({ sleepTimer, lastMinutes, startSleepTimer, cancelSleepTimer: finish }),
        [sleepTimer, lastMinutes, startSleepTimer, finish],
    );

    return {
        context,
        stopsAtTrackEnd: sleepTimer?.kind === 'endOfTrack',
        stopsAtTrackEndRef,
        cancelSleepTimer: finish,
        notifyPlaybackStarted,
    };
}
