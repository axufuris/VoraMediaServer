import { useEffect, useRef } from 'react';
import type { PlayableMedia } from './usePlayer';
import { usePlayerKeySteps } from '../hooks/usePlayerKeySteps';
import { serverVault } from '../utils/serverVault';
import {
    controlsMediaSession,
    isSeekableInMediaSession,
    mediaSessionDetailsFor,
    positionStateFor,
} from '../utils/mediaSessionMetadata';

export interface MediaSessionControls {
    currentMedia: PlayableMedia | null;
    isPlaying: boolean;
    currentTime: number;
    duration: number;
    canGoNext: boolean;
    togglePlayPause: () => void;
    seek: (time: number) => void;
    skipForward: (seconds: number) => void;
    skipBackward: (seconds: number) => void;
    nextTrack: () => void;
    previousTrack: () => void;
    releasePendingStop?: () => void;
}

const HANDLED_ACTIONS: readonly MediaSessionAction[] = [
    'play',
    'pause',
    'stop',
    'seekto',
    'seekbackward',
    'seekforward',
    'previoustrack',
    'nexttrack',
];

function mediaSession(): MediaSession | null {
    if (typeof navigator === 'undefined' || !('mediaSession' in navigator)) return null;
    return navigator.mediaSession;
}

function setHandler(session: MediaSession, action: MediaSessionAction, handler: MediaSessionActionHandler | null) {
    try {
        session.setActionHandler(action, handler);
    } catch {
        return;
    }
}

function clearSession(session: MediaSession) {
    for (const action of HANDLED_ACTIONS) setHandler(session, action, null);
    session.metadata = null;
    session.playbackState = 'none';
}

export function useMediaSession(controls: MediaSessionControls) {
    const { currentMedia, isPlaying, currentTime, duration, canGoNext } = controls;
    const latest = useRef(controls);
    useEffect(() => { latest.current = controls; });

    const steps = usePlayerKeySteps(currentMedia?.serverId);
    const stepsRef = useRef(steps);
    useEffect(() => { stepsRef.current = steps; }, [steps]);

    const active = controlsMediaSession(currentMedia) ? currentMedia : null;
    const title = active?.title;
    const subtitle = active?.subtitle;
    const artist = active?.artist;
    const album = active?.album;
    const serverId = active?.serverId;
    const posterUrl = active?.posterUrl;
    const contextType = active?.playbackContextType;
    const seekable = active ? isSeekableInMediaSession(active) : false;
    const isMusic = contextType === 'Music';

    useEffect(() => {
        const session = mediaSession();
        if (!session || title === undefined || typeof MediaMetadata === 'undefined') return;
        const server = serverId ? serverVault.getServer(serverId) : serverVault.getActiveServer();
        const serverUrl = server?.url || (import.meta.env.VITE_API_BASE_URL as string | undefined)?.replace(/\/api\/?$/, '');
        const details = mediaSessionDetailsFor({ title, subtitle, artist, album, posterUrl, playbackContextType: contextType }, serverUrl, document.baseURI);
        session.metadata = new MediaMetadata({
            title: details.title,
            artist: details.artist,
            album: details.album,
            artwork: details.artworkUrl ? [{ src: details.artworkUrl }] : [],
        });
    }, [title, subtitle, artist, album, posterUrl, contextType, serverId]);

    useEffect(() => {
        const session = mediaSession();
        if (!session || !contextType) return;

        setHandler(session, 'play', () => {
            latest.current.releasePendingStop?.();
            if (!latest.current.isPlaying) latest.current.togglePlayPause();
        });
        setHandler(session, 'pause', () => { if (latest.current.isPlaying) latest.current.togglePlayPause(); });
        setHandler(session, 'stop', () => { if (latest.current.isPlaying) latest.current.togglePlayPause(); });

        if (seekable) {
            setHandler(session, 'seekto', details => {
                if (typeof details.seekTime === 'number') latest.current.seek(details.seekTime);
            });
            setHandler(session, 'seekbackward', details => latest.current.skipBackward(details.seekOffset ?? stepsRef.current.backSeconds));
            setHandler(session, 'seekforward', details => latest.current.skipForward(details.seekOffset ?? stepsRef.current.forwardSeconds));
        } else {
            setHandler(session, 'seekto', null);
            setHandler(session, 'seekbackward', null);
            setHandler(session, 'seekforward', null);
        }

        setHandler(session, 'previoustrack', isMusic ? () => latest.current.previousTrack() : null);
        setHandler(session, 'nexttrack', isMusic && canGoNext ? () => latest.current.nextTrack() : null);
    }, [contextType, seekable, isMusic, canGoNext]);

    useEffect(() => {
        const session = mediaSession();
        if (!session || !contextType) return;
        return () => clearSession(session);
    }, [contextType]);

    useEffect(() => {
        const session = mediaSession();
        if (!session || !contextType) return;
        session.playbackState = isPlaying ? 'playing' : 'paused';
    }, [contextType, isPlaying]);

    useEffect(() => {
        const session = mediaSession();
        if (!session || !seekable || typeof session.setPositionState !== 'function') return;
        const state = positionStateFor(currentTime, duration);
        if (!state) return;
        try {
            session.setPositionState(state);
        } catch {
            return;
        }
    }, [seekable, currentTime, duration]);
}
