import { createContext, useCallback, useContext, useEffect, useMemo, useRef, useState } from 'react';
import { clampSleepMinutes, sleepTimerStore } from '../utils/audioQuality';
import { onProfileLeft } from '../utils/profileSessionEvents';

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
    stopping: boolean;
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
    setLevel: (level: number) => void;
}

export function useSleepTimerState({ active, canEndAtTrackEnd, isRunning, wantsToPlay, pause, markStopped, setLevel }: Args) {
    const [sleepTimer, setSleepTimer] = useState<SleepTimer | null>(null);
    const [stopping, setStopping] = useState(false);
    const [lastMinutes, setLastMinutes] = useState(() => sleepTimerStore.get());
    const stopsAtTrackEndRef = useRef(false);
    useEffect(() => { stopsAtTrackEndRef.current = sleepTimer?.kind === 'endOfTrack'; }, [sleepTimer]);

    const fadeRef = useRef<number | null>(null);
    const waitRef = useRef<number | null>(null);
    const levelRef = useRef(1);
    const pauseNextStartRef = useRef(false);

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
        const resting = pauseNextStartRef.current ? 0 : 1;
        if (levelRef.current !== resting) applyLevel(resting);
    }, [stopFade, applyLevel]);

    const finish = useCallback(() => {
        stopActivity();
        setStopping(false);
        setSleepTimer(null);
    }, [stopActivity]);

    const holdStopped = useCallback(() => {
        stopFade();
        if (waitRef.current !== null) {
            window.clearTimeout(waitRef.current);
            waitRef.current = null;
        }
        pauseNextStartRef.current = true;
        applyLevel(0);
        setStopping(false);
        setSleepTimer(null);
        markStopped();
    }, [stopFade, applyLevel, markStopped]);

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
        if (waitRef.current === null) waitRef.current = window.setTimeout(holdStopped, SLEEP_WAIT_FOR_NEXT_MS);
    }, [stopFade, isRunning, pause, finish, wantsToPlay, applyLevel, holdStopped]);

    const fadeOut = useCallback(() => {
        if (fadeRef.current !== null || waitRef.current !== null) return;
        setStopping(true);
        if (!isRunning()) {
            stopPlayback();
            return;
        }
        const startedAt = Date.now();
        fadeRef.current = window.setInterval(() => {
            const elapsed = Date.now() - startedAt;
            if (elapsed >= SLEEP_FADE_MS) {
                stopPlayback();
                return;
            }
            applyLevel(1 - elapsed / SLEEP_FADE_MS);
        }, SLEEP_FADE_MS / SLEEP_FADE_STEPS);
    }, [isRunning, stopPlayback, applyLevel]);

    const notifyPlaybackStarted = useCallback(() => {
        if (waitRef.current !== null) {
            pause();
            holdStopped();
            return;
        }
        if (!pauseNextStartRef.current) return;
        pause();
        markStopped();
    }, [pause, holdStopped, markStopped]);

    const releasePendingStop = useCallback(() => {
        if (waitRef.current !== null) finish();
    }, [finish]);

    const takeBackPlayback = useCallback(() => {
        pauseNextStartRef.current = false;
        if (fadeRef.current !== null || waitRef.current !== null) finish();
        else if (levelRef.current !== 1) applyLevel(1);
    }, [finish, applyLevel]);

    const endForPause = useCallback((wasRunning: boolean) => {
        if (waitRef.current !== null || (fadeRef.current !== null && !wasRunning)) holdStopped();
        else if (fadeRef.current !== null) finish();
    }, [holdStopped, finish]);

    const release = useCallback(() => {
        pauseNextStartRef.current = false;
        finish();
    }, [finish]);

    const startSleepTimer = useCallback((choice: SleepTimerChoice) => {
        stopActivity();
        setStopping(false);
        if (choice === 'endOfTrack') {
            setSleepTimer({ kind: 'endOfTrack' });
            return;
        }
        const minutes = clampSleepMinutes(choice);
        sleepTimerStore.set(minutes);
        setLastMinutes(minutes);
        setSleepTimer({ kind: 'duration', minutes, endsAt: Date.now() + minutes * 60_000 });
    }, [stopActivity]);

    const dropped = sleepTimer !== null && (!active || (sleepTimer.kind === 'endOfTrack' && !canEndAtTrackEnd));
    if (dropped) {
        setSleepTimer(null);
        setStopping(false);
    }

    useEffect(() => {
        if (active) return;
        pauseNextStartRef.current = false;
        stopActivity();
    }, [active, stopActivity]);

    useEffect(() => () => {
        pauseNextStartRef.current = false;
        stopActivity();
    }, [stopActivity]);

    useEffect(() => {
        if (sleepTimer?.kind !== 'duration') return;
        const handle = window.setTimeout(fadeOut, Math.max(0, sleepTimer.endsAt - Date.now()));
        return () => window.clearTimeout(handle);
    }, [sleepTimer, fadeOut]);

    useEffect(() => onProfileLeft(release), [release]);

    const context = useMemo<SleepTimerContextType>(
        () => ({ sleepTimer, stopping, lastMinutes, startSleepTimer, cancelSleepTimer: finish }),
        [sleepTimer, stopping, lastMinutes, startSleepTimer, finish],
    );

    return {
        context,
        stopsAtTrackEnd: sleepTimer?.kind === 'endOfTrack',
        stopsAtTrackEndRef,
        cancelSleepTimer: finish,
        notifyPlaybackStarted,
        releasePendingStop,
        takeBackPlayback,
        endForPause,
    };
}
