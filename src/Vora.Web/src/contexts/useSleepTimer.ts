import { createContext, useCallback, useContext, useEffect, useMemo, useRef, useState } from 'react';
import { clampSleepMinutes, sleepTimerStore } from '../utils/audioQuality';

export const SLEEP_TIMER_MINUTES = [5, 15, 30, 45, 60, 90] as const;
export const SLEEP_FADE_MS = 10_000;
export const SLEEP_FADE_STEPS = 40;
export const SLEEP_WAIT_FOR_NEXT_MS = 60_000;

const SLEEP_CONTEXTS = new Set(['Music', 'Podcast', 'LiveRadio']);

export const takesSleepTimer = (playbackContextType: string | undefined): boolean =>
    playbackContextType !== undefined && SLEEP_CONTEXTS.has(playbackContextType);

export const endsByItself = (playbackContextType: string | undefined): boolean => playbackContextType !== 'LiveRadio';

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
    canEndAtTrackEnd: boolean;
    isRunning: () => boolean;
    wantsToPlay: () => boolean;
    pause: () => void;
    markStopped: () => void;
    setLevel: (level: number, rampMs: number) => void;
}

export function useSleepTimerState({ active, canEndAtTrackEnd, isRunning, wantsToPlay, pause, markStopped, setLevel }: Args) {
    const [sleepTimer, setSleepTimer] = useState<SleepTimer | null>(null);
    const [lastMinutes, setLastMinutes] = useState(() => sleepTimerStore.get());
    const stopsAtTrackEndRef = useRef(false);
    useEffect(() => { stopsAtTrackEndRef.current = sleepTimer?.kind === 'endOfTrack'; }, [sleepTimer]);

    const fadeRef = useRef<number | null>(null);
    const waitRef = useRef<number | null>(null);
    const levelRef = useRef(1);
    const holdRef = useRef(false);

    const applyLevel = useCallback((level: number, rampMs = 0) => {
        levelRef.current = level;
        setLevel(level, rampMs);
    }, [setLevel]);

    const clearTimers = useCallback(() => {
        if (fadeRef.current !== null) {
            window.clearInterval(fadeRef.current);
            fadeRef.current = null;
        }
        if (waitRef.current !== null) {
            window.clearTimeout(waitRef.current);
            waitRef.current = null;
        }
    }, []);

    const counting = useCallback(() => fadeRef.current !== null || waitRef.current !== null, []);

    const restLevel = useCallback(() => {
        const resting = holdRef.current ? 0 : 1;
        if (levelRef.current !== resting) applyLevel(resting);
    }, [applyLevel]);

    const cancel = useCallback(() => {
        clearTimers();
        restLevel();
        setSleepTimer(null);
    }, [clearTimers, restLevel]);

    const endSilent = useCallback(() => {
        clearTimers();
        if (levelRef.current !== 0) applyLevel(0);
        setSleepTimer(null);
    }, [clearTimers, applyLevel]);

    const holdStopped = useCallback(() => {
        holdRef.current = true;
        endSilent();
        markStopped();
    }, [endSilent, markStopped]);

    const stopPlayback = useCallback(() => {
        if (fadeRef.current !== null) {
            window.clearInterval(fadeRef.current);
            fadeRef.current = null;
        }
        if (isRunning()) {
            applyLevel(0);
            pause();
            endSilent();
            return;
        }
        if (!wantsToPlay()) {
            cancel();
            return;
        }
        applyLevel(0);
        if (waitRef.current === null) waitRef.current = window.setTimeout(holdStopped, SLEEP_WAIT_FOR_NEXT_MS);
    }, [isRunning, pause, endSilent, wantsToPlay, cancel, applyLevel, holdStopped]);

    const fadeOut = useCallback(() => {
        if (counting()) return;
        if (!isRunning()) {
            stopPlayback();
            return;
        }
        const startedAt = Date.now();
        const stepMs = SLEEP_FADE_MS / SLEEP_FADE_STEPS;
        fadeRef.current = window.setInterval(() => {
            const elapsed = Date.now() - startedAt;
            if (elapsed >= SLEEP_FADE_MS) {
                stopPlayback();
                return;
            }
            applyLevel(1 - elapsed / SLEEP_FADE_MS, stepMs);
        }, stepMs);
    }, [counting, isRunning, stopPlayback, applyLevel]);

    const notifyPlaybackStarted = useCallback(() => {
        if (waitRef.current !== null) {
            pause();
            holdStopped();
            return;
        }
        if (holdRef.current) {
            pause();
            markStopped();
            return;
        }
        if (fadeRef.current === null && levelRef.current !== 1) applyLevel(1);
    }, [pause, holdStopped, markStopped, applyLevel]);

    const takeBackPlayback = useCallback(() => {
        if (counting()) return;
        holdRef.current = false;
        if (levelRef.current !== 1) applyLevel(1);
    }, [counting, applyLevel]);

    const endForPause = useCallback((wasRunning: boolean) => {
        if (waitRef.current !== null || (fadeRef.current !== null && !wasRunning)) holdStopped();
    }, [holdStopped]);

    const startSleepTimer = useCallback((choice: SleepTimerChoice) => {
        clearTimers();
        restLevel();
        if (choice === 'endOfTrack') {
            setSleepTimer({ kind: 'endOfTrack' });
            return;
        }
        const minutes = clampSleepMinutes(choice);
        sleepTimerStore.set(minutes);
        setLastMinutes(minutes);
        setSleepTimer({ kind: 'duration', minutes, endsAt: Date.now() + minutes * 60_000 });
    }, [clearTimers, restLevel]);

    const dropped = sleepTimer !== null && (!active || (sleepTimer.kind === 'endOfTrack' && !canEndAtTrackEnd));
    if (dropped) setSleepTimer(null);

    const release = useCallback(() => {
        holdRef.current = false;
        clearTimers();
        restLevel();
    }, [clearTimers, restLevel]);

    useEffect(() => {
        if (!active) release();
    }, [active, release]);

    useEffect(() => release, [release]);

    useEffect(() => {
        if (sleepTimer?.kind !== 'duration') return;
        const handle = window.setTimeout(fadeOut, Math.max(0, sleepTimer.endsAt - Date.now()));
        return () => window.clearTimeout(handle);
    }, [sleepTimer, fadeOut]);

    const context = useMemo<SleepTimerContextType>(
        () => ({ sleepTimer, lastMinutes, startSleepTimer, cancelSleepTimer: cancel }),
        [sleepTimer, lastMinutes, startSleepTimer, cancel],
    );

    return {
        context,
        stopsAtTrackEnd: sleepTimer?.kind === 'endOfTrack',
        stopsAtTrackEndRef,
        cancelSleepTimer: cancel,
        notifyPlaybackStarted,
        takeBackPlayback,
        endForPause,
    };
}
