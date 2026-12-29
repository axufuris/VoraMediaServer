import { createContext, useCallback, useContext, useEffect, useMemo, useRef, useState } from 'react';
import { clampSleepMinutes, SLEEP_MINUTES_KEY, sleepTimerStore } from '../utils/audioQuality';

export const SLEEP_TIMER_MINUTES = [5, 15, 30, 45, 60, 90] as const;
export const SLEEP_FADE_MS = 10_000;
export const SLEEP_FADE_STEPS = 40;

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
    pausedBeforeStart: () => boolean;
    pause: () => void;
    markStopped: () => void;
    setLevel: (level: number, rampMs: number) => void;
    setSilenced: (silenced: boolean) => void;
}

export function useSleepTimerState({ active, canEndAtTrackEnd, isRunning, wantsToPlay, pausedBeforeStart, pause, markStopped, setLevel, setSilenced }: Args) {
    const [sleepTimer, setSleepTimer] = useState<SleepTimer | null>(null);
    const [lastMinutes, setLastMinutes] = useState(() => sleepTimerStore.get());
    const stopsAtTrackEndRef = useRef(false);
    useEffect(() => { stopsAtTrackEndRef.current = sleepTimer?.kind === 'endOfTrack'; }, [sleepTimer]);

    useEffect(() => {
        const onStorage = (e: StorageEvent) => {
            if (e.storageArea !== localStorage || (e.key !== null && e.key !== SLEEP_MINUTES_KEY)) return;
            setLastMinutes(sleepTimerStore.get());
        };
        window.addEventListener('storage', onStorage);
        return () => window.removeEventListener('storage', onStorage);
    }, []);

    const fadeRef = useRef<number | null>(null);
    const levelRef = useRef(1);
    const holdRef = useRef(false);
    const silencedRef = useRef(false);

    const applyLevel = useCallback((level: number, rampMs = 0) => {
        levelRef.current = level;
        setLevel(level, rampMs);
    }, [setLevel]);

    const silence = useCallback((silenced: boolean) => {
        if (silencedRef.current === silenced) return;
        silencedRef.current = silenced;
        setSilenced(silenced);
    }, [setSilenced]);

    const stopFading = useCallback(() => {
        if (fadeRef.current === null) return;
        window.clearInterval(fadeRef.current);
        fadeRef.current = null;
    }, []);

    const restLevel = useCallback(() => {
        const resting = holdRef.current ? 0 : 1;
        if (levelRef.current !== resting) applyLevel(resting);
    }, [applyLevel]);

    const cancel = useCallback(() => {
        stopFading();
        restLevel();
        setSleepTimer(null);
    }, [stopFading, restLevel]);

    const holdStopped = useCallback(() => {
        stopFading();
        holdRef.current = true;
        if (levelRef.current !== 0) applyLevel(0);
        silence(true);
        markStopped();
        setSleepTimer(null);
    }, [stopFading, applyLevel, silence, markStopped]);

    const stopPlayback = useCallback(() => {
        stopFading();
        if (pausedBeforeStart()) {
            holdStopped();
            return;
        }
        if (!isRunning() && !wantsToPlay()) {
            cancel();
            return;
        }
        applyLevel(0);
        pause();
        holdStopped();
    }, [stopFading, pausedBeforeStart, isRunning, wantsToPlay, cancel, applyLevel, pause, holdStopped]);

    const fadeOut = useCallback(() => {
        if (fadeRef.current !== null) return;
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
    }, [isRunning, stopPlayback, applyLevel]);

    const notifyPlaybackStarted = useCallback(() => {
        if (holdRef.current) {
            pause();
            markStopped();
            return;
        }
        if (fadeRef.current === null && levelRef.current !== 1) applyLevel(1);
    }, [pause, markStopped, applyLevel]);

    const takeBackPlayback = useCallback(() => {
        if (fadeRef.current !== null) return;
        holdRef.current = false;
        silence(false);
        if (levelRef.current !== 1) applyLevel(1);
    }, [silence, applyLevel]);

    const endForPause = useCallback((wasRunning: boolean) => {
        if (fadeRef.current !== null && !wasRunning) holdStopped();
    }, [holdStopped]);

    const startSleepTimer = useCallback((choice: SleepTimerChoice) => {
        stopFading();
        restLevel();
        if (choice === 'endOfTrack') {
            setSleepTimer({ kind: 'endOfTrack' });
            return;
        }
        const minutes = clampSleepMinutes(choice);
        sleepTimerStore.set(minutes);
        setLastMinutes(minutes);
        setSleepTimer({ kind: 'duration', minutes, endsAt: Date.now() + minutes * 60_000 });
    }, [stopFading, restLevel]);

    const dropped = sleepTimer !== null && (!active || (sleepTimer.kind === 'endOfTrack' && !canEndAtTrackEnd));
    if (dropped) setSleepTimer(null);

    const release = useCallback(() => {
        holdRef.current = false;
        stopFading();
        silence(false);
        restLevel();
    }, [stopFading, silence, restLevel]);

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
