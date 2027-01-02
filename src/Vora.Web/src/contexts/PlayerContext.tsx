import { useState, useRef, useEffect, useCallback, useMemo, type ReactNode } from 'react';
import { streamingService } from '../api/Streaming/streamingService';
import { finishStreamSession } from '../api/Streaming/finishStreamSession';
import { useSignalREvent } from '../hooks/useSignalREvent';
import { musicService, type AudioQualityVM, type MusicSource, type RadioSeed } from '../api/Music/musicService';
import { serverVault } from '../utils/serverVault';
import { audioQualityStore, crossfadeStore, eqPresetStore, EQ_PRESETS } from '../utils/audioQuality';
import { StorageKeys } from '../utils/storageKeys';
import { playerCoversPage, usesNowPlayingScreen } from '../utils/nowPlayingScreen';
import { PlayerCoversPageContext } from './playerCover';
import { songCredits, songCreditsOf, trackSubtitle } from '../utils/trackSubtitle';
import { safeMediaUrl } from '../utils/safeUrl';
import { playQualifies } from '../utils/playQualification';
import { useDialog } from '../dialogs';
import {
    PlayerContext,
    PlayerTimeContext,
    type PlayableMedia,
    type RepeatMode,
    type PlayerContextType,
    type PlayerTimeContextType,
    type PlayWishHold,
} from './usePlayer';
import { PlaybackTransportContext, type PlaybackTransportHost } from './usePlaybackTransport';
import { useMusicResumeSaver } from './useMusicResumeSaver';
import { useMediaSession } from './useMediaSession';
import { SleepTimerContext, endsByItself, takesSleepTimer, useSleepTimerState } from './useSleepTimer';
import { mediaElementSnapshot, pingsPaused, type ElementTimeline, type EngineSnapshot, type PlaybackTransport } from '../components/Player/engine/PlaybackEngine';
import { watchWaiting } from '../components/Player/engine/mediaWaiting';
import Button from '../components/Client/Primitives/Button';

const SleptAfterMs = 90_000;

interface PendingPlay {
    trackId: string;
    serverId?: string;
    furthestSeconds: number;
    trackDuration: number;
    completed: boolean;
    source?: MusicSource;
}

export function PlayerProvider({ children }: { children: ReactNode }) {
    const dialog = useDialog();
    const [currentMedia, setCurrentMedia] = useState<PlayableMedia | null>(null);
    const [isPlaying, setIsPlaying] = useState(false);
    const isPlayingRef = useRef(false);
    const showPlaying = useCallback((playing: boolean) => {
        isPlayingRef.current = playing;
        setIsPlaying(playing);
    }, []);
    const [isMinimized, setIsMinimized] = useState(false);
    const isMinimizedRef = useRef(false);
    useEffect(() => { isMinimizedRef.current = isMinimized; }, [isMinimized]);
    const [currentTime, setCurrentTime] = useState(0);
    const [duration, setDuration] = useState(0);
    const [volume, setVolumeState] = useState(1);
    const volumeRef = useRef(1);
    const [sessionId, setSessionId] = useState<string | null>(null);

    const [adminMessage, setAdminMessage] = useState<string | null>(null);
    const videoRef = useRef<HTMLVideoElement>(null);
    const transportRef = useRef<PlaybackTransport | null>(null);
    const timelineRef = useRef<ElementTimeline | null>(null);

    const readPlayback = useCallback((): EngineSnapshot => {
        const transport = transportRef.current;
        if (transport) return transport.snapshot();
        const snapshot = mediaElementSnapshot(videoRef.current);
        const timeline = timelineRef.current;
        return timeline ? { ...snapshot, position: timeline.position, duration: timeline.duration } : snapshot;
    }, []);

    const attachTimeline = useCallback((timeline: ElementTimeline) => {
        timelineRef.current = timeline;
        setDuration(timeline.duration);
        return () => {
            if (timelineRef.current === timeline) timelineRef.current = null;
        };
    }, []);

    const moveElement = useCallback((video: HTMLVideoElement, seconds: number) => {
        if (timelineRef.current) timelineRef.current.seek(seconds);
        else video.currentTime = seconds;
        setCurrentTime(seconds);
    }, []);

    const attachTransport = useCallback((transport: PlaybackTransport) => {
        transportRef.current = transport;
        const detach = transport.on(event => {
            if (event.type === 'time') {
                setCurrentTime(event.position);
                setDuration(event.duration);
            } else if (event.type === 'paused') {
                showPlaying(!event.paused);
            } else if (event.type === 'ended') {
                showPlaying(false);
            }
        });
        return () => {
            detach();
            if (transportRef.current === transport) transportRef.current = null;
        };
    }, [showPlaying]);

    const currentMediaRef = useRef<PlayableMedia | null>(null);
    useEffect(() => { currentMediaRef.current = currentMedia; }, [currentMedia]);

    const audioContextRef = useRef<AudioContext | null>(null);
    const audioSourceRef = useRef<MediaElementAudioSourceNode | null>(null);
    const audioGainRef = useRef<GainNode | null>(null);
    const audioEqNodesRef = useRef<BiquadFilterNode[]>([]);
    const audioAnalyserRef = useRef<AnalyserNode | null>(null);
    const audioSleepGainRef = useRef<GainNode | null>(null);
    const fadingOutRef = useRef(false);

    const sleepLevelRef = useRef(1);
    const sleepSilencedRef = useRef(false);
    const applyOutputVolume = useCallback((rampMs = 0) => {
        const video = videoRef.current;
        const level = sleepLevelRef.current;
        const sleepGain = audioSleepGainRef.current;
        const ctx = audioContextRef.current;
        const inGraph = !!video && !!sleepGain && audioSourceRef.current?.mediaElement === video;
        if (sleepGain && ctx) {
            const target = inGraph ? level : 1;
            const now = ctx.currentTime;
            sleepGain.gain.cancelScheduledValues(now);
            if (rampMs > 0 && inGraph) {
                sleepGain.gain.setValueAtTime(sleepGain.gain.value, now);
                sleepGain.gain.linearRampToValueAtTime(target, now + rampMs / 1000);
            } else {
                sleepGain.gain.value = target;
            }
        }
        if (video) {
            video.volume = volumeRef.current * (inGraph ? 1 : level);
            video.muted = !inGraph && sleepSilencedRef.current;
        }
    }, []);
    const setSleepLevel = useCallback((level: number, rampMs: number) => {
        sleepLevelRef.current = level;
        applyOutputVolume(rampMs);
    }, [applyOutputVolume]);
    const setSleepSilenced = useCallback((silenced: boolean) => {
        sleepSilencedRef.current = silenced;
        applyOutputVolume();
    }, [applyOutputVolume]);
    const isAudioRunning = useCallback(() => {
        const video = videoRef.current;
        return !!video && !video.paused && !video.ended;
    }, []);
    const wantsToPlay = useCallback(() => isPlayingRef.current, []);
    const pauseForSleep = useCallback(() => {
        videoRef.current?.pause();
    }, []);
    const showStopped = useCallback(() => showPlaying(false), [showPlaying]);
    const heldWishRef = useRef<HTMLMediaElement | null>(null);
    const holdPlayWish = useCallback((element: HTMLMediaElement): PlayWishHold => {
        heldWishRef.current = element;
        const release = () => {
            if (heldWishRef.current === element) heldWishRef.current = null;
        };
        return {
            release,
            giveUp: () => {
                release();
                if (element !== videoRef.current) return;
                element.pause();
                showPlaying(false);
            },
        };
    }, [showPlaying]);
    const playIfWanted = useCallback((element: HTMLMediaElement) => {
        if (!isPlayingRef.current) return;
        element.play().catch((error: DOMException) => {
            if (error.name === 'AbortError') return;
            const stillThere = element === videoRef.current && element.paused;
            const blocked = error.name === 'NotAllowedError';
            if (!blocked && heldWishRef.current === element) return;
            if (stillThere && (blocked || (element.error !== null && element.currentSrc !== ''))) showPlaying(false);
            if (!blocked || !stillThere) console.error(`The browser would not play the stream (${error.name}):`, error);
        });
    }, [showPlaying]);
    const { context: sleepTimerValue, stopsAtTrackEnd, stopsAtTrackEndRef, cancelSleepTimer, notifyPlaybackStarted, takeBackPlayback: releaseSleepStop, endForPause } = useSleepTimerState({
        active: takesSleepTimer(currentMedia?.playbackContextType),
        canEndAtTrackEnd: endsByItself(currentMedia?.playbackContextType),
        isRunning: isAudioRunning,
        wantsToPlay,
        pause: pauseForSleep,
        markStopped: showStopped,
        setLevel: setSleepLevel,
        setSilenced: setSleepSilenced,
    });

    const [queue, setQueue] = useState<PlayableMedia[]>([]);
    const [queueIndex, setQueueIndex] = useState(0);
    const queueRef = useRef<PlayableMedia[]>([]);
    const queueIndexRef = useRef(0);
    useEffect(() => { queueRef.current = queue; }, [queue]);
    useEffect(() => { queueIndexRef.current = queueIndex; }, [queueIndex]);

    const [isFullscreen, setIsFullscreen] = useState(false);

    const [isShuffled, setIsShuffled] = useState(false);
    const [repeatMode, setRepeatMode] = useState<RepeatMode>('off');
    const repeatModeRef = useRef<RepeatMode>('off');
    useEffect(() => { repeatModeRef.current = repeatMode; }, [repeatMode]);
    const linearQueueRef = useRef<PlayableMedia[]>([]);

    // The listen in progress. It is posted when the track ENDS rather than the
    // moment it qualifies, because the old code recorded at the thirty-second
    // mark and then blocked itself from recording again — so every row stored
    // "30 seconds, not completed" no matter how much was really heard, and the
    // depth of a listen was never captured even though the column existed.
    const pendingPlayRef = useRef<PendingPlay | null>(null);

    const flushPendingPlay = useCallback(() => {
        const pending = pendingPlayRef.current;
        pendingPlayRef.current = null;
        if (!pending) return;
        if (!playQualifies(pending.furthestSeconds, pending.trackDuration)) return;

        musicService
            .recordPlay(pending.trackId, Math.floor(pending.furthestSeconds), pending.completed, pending.serverId, pending.source)
            .catch(() => { /* ignore */ });
    }, []);

    const currentServerIdRef = useRef<string | undefined>(undefined);
    useEffect(() => {
        currentServerIdRef.current = currentMedia?.serverId;
    }, [currentMedia?.serverId]);
    // Plain values rather than the object, so the same track queued again from
    // the same place is not a new listen.
    const musicSourceType = currentMedia?.musicSource?.type;
    const musicSourceId = currentMedia?.musicSource?.id;
    useEffect(() => {
        // Runs after currentMedia has already changed, so the pending listen still
        // belongs to the track being left.
        flushPendingPlay();
        if (currentMedia?.playbackContextType === 'Music' && currentMedia.id) {
            pendingPlayRef.current = {
                trackId: currentMedia.id,
                serverId: currentMedia.serverId,
                furthestSeconds: 0,
                trackDuration: 0,
                completed: false,
                source: musicSourceType && musicSourceId ? { type: musicSourceType, id: musicSourceId } : undefined,
            };
            musicService.updateNowPlaying(currentMedia.id, currentMedia.serverId).catch(() => { /* ignore */ });
        }
    }, [currentMedia?.id, currentMedia?.serverId, currentMedia?.playbackContextType, musicSourceType, musicSourceId, flushPendingPlay]);

    // Closing the tab mid-track would otherwise throw the listen away, and a
    // track someone played out and then closed is the strongest signal there is.
    useEffect(() => {
        const onPageHide = () => flushPendingPlay();
        window.addEventListener('pagehide', onPageHide);
        return () => window.removeEventListener('pagehide', onPageHide);
    }, [flushPendingPlay]);

    useEffect(() => {
        if (currentMedia?.playbackContextType !== 'Music' || !currentMedia.id) return;
        if (!isPlaying) return;

        const credits = songCreditsOf({ subtitle: currentMedia.subtitle, artist: currentMedia.artist, album: currentMedia.album });
        const sendBeat = () => {
            const video = videoRef.current;
            musicService.playbackHeartbeat({
                trackId: currentMedia.id,
                trackTitle: currentMedia.title,
                artist: credits.artist || undefined,
                albumTitle: credits.album || undefined,
                albumArtworkUrl: currentMedia.posterUrl,
                durationSeconds: video?.duration && isFinite(video.duration) ? Math.floor(video.duration) : undefined,
                currentTimeSeconds: video?.currentTime
            }, currentMedia.serverId);
        };

        sendBeat();
        const interval = setInterval(sendBeat, 10000);
        return () => clearInterval(interval);
    }, [currentMedia?.id, currentMedia?.serverId, currentMedia?.playbackContextType, currentMedia?.title, currentMedia?.subtitle, currentMedia?.artist, currentMedia?.album, currentMedia?.posterUrl, isPlaying]);

    useEffect(() => {
        return () => {
            if (!localStorage.getItem(StorageKeys.profileToken) && !localStorage.getItem(StorageKeys.accountToken)) return;
            musicService.playbackStop(currentServerIdRef.current).catch(() => { /* ignore */ });
        };
    }, []);

    const [radioSeed, setRadioSeed] = useState<RadioSeed | null>(null);
    const [radioLabel, setRadioLabel] = useState<string | null>(null);
    const radioExtendingRef = useRef(false);

    const readPosition = useCallback(() => readPlayback().position, [readPlayback]);
    const resumeSaver = useMusicResumeSaver({ queue, queueIndex, isPlaying, isRadio: radioSeed !== null, readPosition });
    const flushResume = resumeSaver.flush;
    const clearResumeRef = useRef(resumeSaver.clear);
    useEffect(() => { clearResumeRef.current = resumeSaver.clear; }, [resumeSaver.clear]);

    const preloadAudioRef = useRef<HTMLAudioElement | null>(null);
    const preloadedUrlRef = useRef<string | null>(null);
    const preloadedTrackUrlRef = useRef<{ id: string; url: string; quality: AudioQualityVM | null } | null>(null);


    const applyEqPreset = useCallback((preset: ReturnType<typeof eqPresetStore.get>) => {
        const ctx = audioContextRef.current;
        const source = audioSourceRef.current;
        const gain = audioGainRef.current;
        if (!ctx || !source || !gain) return;
        try { source.disconnect(); } catch { /* ignore */ }
        for (const n of audioEqNodesRef.current) { try { n.disconnect(); } catch { /* ignore */ } }
        audioEqNodesRef.current = [];

        const bands = EQ_PRESETS[preset] ?? [];
        if (bands.length === 0) {
            source.connect(gain);
            return;
        }
        const filters = bands.map(b => {
            const f = ctx.createBiquadFilter();
            f.type = b.type;
            f.frequency.value = b.freq;
            f.gain.value = b.gain;
            f.Q.value = b.q;
            return f;
        });
        let prev: AudioNode = source;
        for (const f of filters) {
            prev.connect(f);
            prev = f;
        }
        prev.connect(gain);
        audioEqNodesRef.current = filters;
    }, []);

    const ensureAudioContext = useCallback((): AudioContext | null => {
        const existing = audioContextRef.current;
        if (existing) return existing;
        const Ctx = window.AudioContext ?? (window as Window & { webkitAudioContext?: typeof AudioContext }).webkitAudioContext;
        if (!Ctx) return null;
        const ctx = new Ctx();
        const gain = ctx.createGain();
        gain.gain.value = 1;
        const sleepGain = ctx.createGain();
        sleepGain.gain.value = 1;
        const analyser = ctx.createAnalyser();
        analyser.fftSize = 2048;
        analyser.smoothingTimeConstant = 0.8;
        gain.connect(sleepGain);
        sleepGain.connect(analyser);
        analyser.connect(ctx.destination);
        audioContextRef.current = ctx;
        audioGainRef.current = gain;
        audioSleepGainRef.current = sleepGain;
        audioAnalyserRef.current = analyser;
        return ctx;
    }, []);

    const wakeAudioGraph = useCallback((playbackContextType: string | undefined) => {
        if (playbackContextType !== 'Music') return;
        try {
            const ctx = ensureAudioContext();
            if (ctx && ctx.state !== 'running' && ctx.state !== 'closed') ctx.resume().catch(() => { /* ignore */ });
        } catch (err) {
            console.warn('AudioContext resume failed', err);
        }
    }, [ensureAudioContext]);

    const takeBackPlayback = useCallback((playbackContextType: string | undefined = currentMediaRef.current?.playbackContextType) => {
        wakeAudioGraph(playbackContextType);
        releaseSleepStop();
    }, [wakeAudioGraph, releaseSleepStop]);

    const ensureAudioGraph = useCallback(() => {
        const video = videoRef.current;
        if (!video) return;
        if (audioContextRef.current && audioSourceRef.current?.mediaElement === video) return;
        try {
            const ctx = ensureAudioContext();
            if (!ctx) return;
            try { audioSourceRef.current?.disconnect(); } catch { /* ignore */ }
            audioSourceRef.current = ctx.createMediaElementSource(video);
            applyEqPreset(eqPresetStore.get());
            applyOutputVolume();
        } catch (err) {
            console.warn('AudioContext setup failed', err);
        }
    }, [ensureAudioContext, applyEqPreset, applyOutputVolume]);

    useEffect(() => {
        if (currentMedia?.playbackContextType !== 'Music') return;
        let cancelled = false;
        const attempt = (retry: number) => {
            if (cancelled) return;
            if (!videoRef.current && retry < 20) {
                setTimeout(() => attempt(retry + 1), 100);
                return;
            }
            ensureAudioGraph();
            wakeAudioGraph(currentMediaRef.current?.playbackContextType);
        };
        attempt(0);
        return () => { cancelled = true; };
    }, [currentMedia?.id, currentMedia?.playbackContextType, ensureAudioGraph, wakeAudioGraph]);

    useEffect(() => {
        const gain = audioGainRef.current;
        if (!gain || !audioContextRef.current) return;
        if (currentMedia?.playbackContextType !== 'Music') {
            fadingOutRef.current = false;
            try { gain.gain.cancelScheduledValues(audioContextRef.current.currentTime); gain.gain.value = 1; } catch { /* ignore */ }
            return;
        }
        if (stopsAtTrackEnd) return;
        const crossfade = crossfadeStore.get();
        if (crossfade <= 0 || duration <= 0) return;
        const remaining = duration - currentTime;
        const nextItem = queue[queueIndex + 1];
        if (remaining > crossfade || remaining <= 0 || !nextItem) {
            if (!fadingOutRef.current) {
                try { gain.gain.cancelScheduledValues(audioContextRef.current.currentTime); gain.gain.value = 1; } catch { /* ignore */ }
            }
            return;
        }
        if (fadingOutRef.current) return;
        fadingOutRef.current = true;
        try {
            const now = audioContextRef.current.currentTime;
            gain.gain.cancelScheduledValues(now);
            gain.gain.setValueAtTime(gain.gain.value, now);
            gain.gain.linearRampToValueAtTime(0.01, now + remaining);
        } catch { /* ignore */ }
    }, [currentTime, duration, queue, queueIndex, currentMedia?.playbackContextType, stopsAtTrackEnd]);

    useEffect(() => {
        fadingOutRef.current = false;
        const gain = audioGainRef.current;
        const ctx = audioContextRef.current;
        if (!gain || !ctx) return;
        try {
            const crossfade = crossfadeStore.get();
            const now = ctx.currentTime;
            gain.gain.cancelScheduledValues(now);
            if (crossfade > 0 && currentMedia?.playbackContextType === 'Music') {
                gain.gain.setValueAtTime(0.01, now);
                gain.gain.linearRampToValueAtTime(1, now + Math.min(crossfade, 3));
            } else {
                gain.gain.value = 1;
            }
        } catch { /* ignore */ }
    }, [currentMedia?.id, currentMedia?.playbackContextType]);

    useEffect(() => {
        const onEqChange = () => applyEqPreset(eqPresetStore.get());
        window.addEventListener('audio-eq-changed', onEqChange);
        return () => window.removeEventListener('audio-eq-changed', onEqChange);
    }, [applyEqPreset]);

    useEffect(() => {
        const onQualityChange = () => {
            const media = currentMediaRef.current;
            if (!media || media.playbackContextType !== 'Music' || !media.id) return;
            const idx = queueIndexRef.current;
            const q = queueRef.current;
            const item = q[idx];
            if (!item) return;
            const trackId = media.id;
            const server = media.serverId ? serverVault.getServer(media.serverId) : serverVault.getActiveServer();
            const baseUrl = server?.url || (import.meta.env.VITE_API_BASE_URL as string | undefined)?.replace(/\/api\/?$/, '') || '';
            const resumeAt = videoRef.current?.currentTime ?? 0;
            preloadedUrlRef.current = null;
            preloadedTrackUrlRef.current = null;
            musicService.resolveTrackStream(trackId, baseUrl, audioQualityStore.get(), media.serverId)
                .then((stream) => {
                    if (currentMediaRef.current?.id !== trackId) return;
                    const newItem = { ...item, streamUrl: stream.url, streamQuality: stream.quality };
                    const updatedQueue = [...queueRef.current];
                    updatedQueue[idx] = newItem;
                    setQueue(updatedQueue);
                    queueRef.current = updatedQueue;
                    setCurrentMedia(resumeAt > 0 ? { ...newItem, startPosition: resumeAt } : newItem);
                })
                .catch(() => { /* ignore */ });
        };
        window.addEventListener('audio-quality-changed', onQualityChange);
        return () => window.removeEventListener('audio-quality-changed', onQualityChange);
    }, []);

    useEffect(() => {
        preloadedUrlRef.current = null;
        preloadedTrackUrlRef.current = null;
        if (preloadAudioRef.current) {
            preloadAudioRef.current.removeAttribute('src');
            preloadAudioRef.current.load();
        }
    }, [currentMedia?.id]);

    useEffect(() => {
        if (currentMedia?.playbackContextType !== 'Music') return;
        if (duration <= 0) return;
        const remaining = duration - currentTime;
        if (remaining > 8 || remaining <= 0) return;
        const nextIndex = queueIndex + 1;
        const nextItem = queue[nextIndex];
        if (!nextItem || !nextItem.id) return;
        if (preloadedUrlRef.current === nextItem.id) return;
        const el = preloadAudioRef.current;
        if (!el) return;
        preloadedUrlRef.current = nextItem.id;
        const server = nextItem.serverId ? serverVault.getServer(nextItem.serverId) : serverVault.getActiveServer();
        const baseUrl = server?.url || (import.meta.env.VITE_API_BASE_URL as string | undefined)?.replace(/\/api\/?$/, '') || '';
        musicService.resolveTrackStream(nextItem.id, baseUrl, audioQualityStore.get(), nextItem.serverId)
            .then((stream) => {
                const safeUrl = safeMediaUrl(stream.url);
                if (preloadedUrlRef.current !== nextItem.id || !safeUrl) return;
                preloadedTrackUrlRef.current = { id: nextItem.id, url: safeUrl, quality: stream.quality };
                try {
                    el.src = safeUrl;
                    el.load();
                } catch {
                    /* ignore */
                }
            })
            .catch(() => { /* ignore */ });
    }, [currentTime, duration, queue, queueIndex, currentMedia?.playbackContextType]);

    const startMedia = useCallback((media: PlayableMedia) => {
        if (media.sessionId) setSessionId(media.sessionId);
        const nowPlaying = usesNowPlayingScreen(media);
        setIsMinimized(nowPlaying);
        if (!nowPlaying) setIsFullscreen(false);
        showPlaying(nowPlaying || !transportRef.current?.snapshot().paused);

        if (media.playbackContextType === 'Music' && media.id) {
            const preloaded = preloadedTrackUrlRef.current;
            if (preloaded && preloaded.id === media.id) {
                preloadedTrackUrlRef.current = null;
                setCurrentMedia({ ...media, streamUrl: preloaded.url, streamQuality: preloaded.quality });
                return;
            }
            setCurrentMedia({ ...media, streamUrl: '' });
            const server = media.serverId ? serverVault.getServer(media.serverId) : serverVault.getActiveServer();
            const baseUrl = server?.url || (import.meta.env.VITE_API_BASE_URL as string | undefined)?.replace(/\/api\/?$/, '') || '';
            musicService.resolveTrackStream(media.id, baseUrl, audioQualityStore.get(), media.serverId)
                .then((stream) => {
                    setCurrentMedia((cur) => (cur && cur.id === media.id ? { ...cur, streamUrl: stream.url, streamQuality: stream.quality } : cur));
                })
                .catch(() => { /* ignore */ });
            return;
        }

        setCurrentMedia(media);
    }, [showPlaying]);

    const playMedia = useCallback((media: PlayableMedia) => {
        takeBackPlayback(media.playbackContextType);
        startMedia(media);
    }, [takeBackPlayback, startMedia]);

    const playMediaRef = useRef(startMedia);
    useEffect(() => { playMediaRef.current = startMedia; }, [startMedia]);

    const currentMediaId = currentMedia?.id;

    // Closing the player unmounts its <video>, and a new session re-keys the
    // video player's, so the next one starts at the browser's full volume
    // while the slider still shows the level picked before. Each new element
    // is given that level as soon as it is there.
    useEffect(() => {
        applyOutputVolume();
    }, [currentMediaId, currentMedia?.sessionId, applyOutputVolume]);

    useEffect(() => {
        const video = videoRef.current;
        if (!video) return;
        watchWaiting(video);

        const updateTime = () => {
            setCurrentTime(timelineRef.current?.position ?? video.currentTime);
            const media = currentMediaRef.current;
            const pending = pendingPlayRef.current;
            if (media?.playbackContextType === 'Music' && media.id && pending?.trackId === media.id) {
                // Furthest reached, not latest: seeking backwards to replay a
                // passage should not reduce how much of the track was heard.
                pending.furthestSeconds = Math.max(pending.furthestSeconds, video.currentTime);
                if (video.duration > 0) pending.trackDuration = video.duration;
            }
        };

        const onLoadedMetadata = () => {
            setDuration(timelineRef.current?.duration ?? video.duration);
            const media = currentMediaRef.current;
            if (media?.playbackContextType !== 'Audiobook' && media?.startPosition && media.startPosition > 0) {
                video.currentTime = media.startPosition;
            }
        };

        const onDurationChange = () => setDuration(timelineRef.current?.duration ?? video.duration);
        const onPlay = () => {
            if (video.paused) return;
            showPlaying(true);
            notifyPlaybackStarted();
            wakeAudioGraph(currentMediaRef.current?.playbackContextType);
        };
        const onPause = () => {
            if (video.isConnected && !timelineRef.current?.isBetweenParts) showPlaying(false);
        };
        const playNextBook = (ended: PlayableMedia) => {
            const at = queueIndexRef.current;
            const next = queueRef.current[at + 1];
            if (currentMediaRef.current !== ended || queueRef.current[at]?.id !== ended.id || next?.playbackContextType !== 'Audiobook') return;
            const staysSmall = isMinimizedRef.current;
            setQueueIndex(at + 1);
            queueIndexRef.current = at + 1;
            playMediaRef.current(next);
            setIsMinimized(staysSmall);
        };
        const onEnded = () => {
            if (timelineRef.current?.isBetweenParts) return;
            showPlaying(false);
            const media = currentMediaRef.current;
            if (media?.playbackContextType !== 'Music') {
                if (stopsAtTrackEndRef.current) cancelSleepTimer();
                else if (media?.playbackContextType === 'Audiobook') window.setTimeout(() => playNextBook(media), 0);
                return;
            }

            const pending = pendingPlayRef.current;
            if (pending?.trackId === media.id) {
                pending.furthestSeconds = Math.max(pending.furthestSeconds, video.currentTime);
                pending.completed = true;
                flushPendingPlay();
            }
            const q = queueRef.current;
            const idx = queueIndexRef.current;
            const mode = repeatModeRef.current;
            const play = playMediaRef.current;

            if (stopsAtTrackEndRef.current) {
                cancelSleepTimer();
                fadingOutRef.current = false;
                const gain = audioGainRef.current;
                const ctx = audioContextRef.current;
                if (gain && ctx) {
                    gain.gain.cancelScheduledValues(ctx.currentTime);
                    gain.gain.value = 1;
                }
                if (mode === 'off' && idx >= q.length - 1) clearResumeRef.current(media);
                return;
            }

            if (mode === 'one' && q.length > 0) {
                play(q[idx]);
                return;
            }
            if (idx < q.length - 1) {
                const newIndex = idx + 1;
                setQueueIndex(newIndex);
                queueIndexRef.current = newIndex;
                play(q[newIndex]);
                return;
            }
            if (mode === 'all' && q.length > 0) {
                setQueueIndex(0);
                queueIndexRef.current = 0;
                play(q[0]);
                return;
            }
            clearResumeRef.current(media);
        };

        video.addEventListener('timeupdate', updateTime);
        video.addEventListener('loadedmetadata', onLoadedMetadata);
        video.addEventListener('durationchange', onDurationChange);
        video.addEventListener('play', onPlay);
        video.addEventListener('pause', onPause);
        video.addEventListener('ended', onEnded);

        return () => {
            video.removeEventListener('timeupdate', updateTime);
            video.removeEventListener('loadedmetadata', onLoadedMetadata);
            video.removeEventListener('durationchange', onDurationChange);
            video.removeEventListener('play', onPlay);
            video.removeEventListener('pause', onPause);
            video.removeEventListener('ended', onEnded);
        };
        // currentMedia.sessionId is the <video> element's React key, so the
        // element re-mounts when it changes (e.g. a quality switch starts a new
        // session). Re-run so these listeners bind to the new element — otherwise
        // timeupdate/duration stop updating and the scrubber freezes at 0:00.
    }, [currentMediaId, currentMedia?.sessionId, flushPendingPlay, cancelSleepTimer, stopsAtTrackEndRef, notifyPlaybackStarted, wakeAudioGraph, showPlaying]);

    useEffect(() => {
        if (!sessionId) return;
        let heardAt = Date.now();

        const ping = async (paused: boolean) => {
            const playback = readPlayback();
            try {
                await streamingService.pingSession(sessionId, playback.position, playback.duration, paused || pingsPaused(playback), currentServerIdRef.current);
            } catch (error) {
                console.error("Failed to ping stream session", error);
            }
        };

        const pausedAfterSleep = () => {
            const now = Date.now();
            const slept = now - heardAt > SleptAfterMs;
            heardAt = now;
            const video = videoRef.current;
            if (!slept || transportRef.current || !video) return false;
            video.pause();
            return true;
        };

        const tick = () => { void ping(pausedAfterSleep()); };
        const woke = () => { if (pausedAfterSleep()) void ping(true); };
        const shown = () => { if (document.visibilityState === 'visible') woke(); };

        const interval = setInterval(tick, 10000);
        document.addEventListener('resume', woke);
        document.addEventListener('visibilitychange', shown);
        return () => {
            clearInterval(interval);
            document.removeEventListener('resume', woke);
            document.removeEventListener('visibilitychange', shown);
        };
    }, [sessionId, readPlayback]);

    // The player goes away first and the server hears about it after, so a
    // slow or stuck server cannot leave Close looking as if it did nothing.
    const closePlayer = useCallback(async () => {
        const media = currentMediaRef.current;
        const closingSessionId = sessionId;
        const finalPlayback = readPlayback();
        const { position: finalPos, duration: finalDur } = finalPlayback;
        const finalPaused = pingsPaused(finalPlayback);
        if (media?.playbackContextType === 'Music') flushResume(finalPos);
        const transport = transportRef.current;
        if (transport) {
            void transport.stop();
        } else if (videoRef.current) {
            videoRef.current.pause();
            videoRef.current.src = "";
        }
        if (media?.playbackContextType === 'Music') {
            musicService.playbackStop(media.serverId).catch(() => { /* ignore */ });
        }
        setCurrentMedia(null);
        setIsFullscreen(false);
        setSessionId(null);
        showPlaying(false);
        setQueue([]);
        setQueueIndex(0);
        queueRef.current = [];
        queueIndexRef.current = 0;
        linearQueueRef.current = [];
        if (closingSessionId) {
            try {
                await finishStreamSession(closingSessionId, finalPos, finalDur, finalPaused, media?.serverId);
            } catch (error) {
                console.error("Failed to stop session remotely", error);
            }
        }
    }, [sessionId, readPlayback, flushResume, showPlaying]);

    const playQueue = useCallback((items: PlayableMedia[], startIndex = 0, startPosition?: number) => {
        if (items.length === 0) return;
        takeBackPlayback(items[Math.max(0, Math.min(startIndex, items.length - 1))].playbackContextType);
        setRadioSeed(null);
        setRadioLabel(null);
        const safeIndex = Math.max(0, Math.min(startIndex, items.length - 1));
        linearQueueRef.current = [...items];

        let finalItems = items;
        let finalIndex = safeIndex;
        if (isShuffled && items[safeIndex].playbackContextType !== 'Audiobook') {
            const head = items[safeIndex];
            const rest = items.filter((_, i) => i !== safeIndex);
            for (let i = rest.length - 1; i > 0; i--) {
                const j = Math.floor(Math.random() * (i + 1));
                [rest[i], rest[j]] = [rest[j], rest[i]];
            }
            finalItems = [head, ...rest];
            finalIndex = 0;
        }

        setQueue(finalItems);
        setQueueIndex(finalIndex);
        queueRef.current = finalItems;
        queueIndexRef.current = finalIndex;
        if (usesNowPlayingScreen(finalItems[finalIndex])) setIsFullscreen(true);
        const first = finalItems[finalIndex];
        playMediaRef.current(startPosition && startPosition > 0 ? { ...first, startPosition } : first);
    }, [isShuffled, takeBackPlayback]);

    const startRadio = useCallback((seed: RadioSeed, label: string, items: PlayableMedia[]) => {
        if (items.length === 0) return;
        takeBackPlayback(items[0].playbackContextType);
        linearQueueRef.current = [...items];
        setQueue(items);
        setQueueIndex(0);
        queueRef.current = items;
        queueIndexRef.current = 0;
        setRadioSeed(seed);
        setRadioLabel(label);
        if (usesNowPlayingScreen(items[0])) setIsFullscreen(true);
        playMediaRef.current(items[0]);
    }, [takeBackPlayback]);

    useEffect(() => {
        if (!radioSeed) return;
        if (queue.length === 0) return;
        if (radioExtendingRef.current) return;
        const remaining = queue.length - 1 - queueIndex;
        if (remaining > 3) return;

        radioExtendingRef.current = true;
        const excludeIds = queue.map(q => q.id);
        const sourceServerId = queue[queueIndex]?.serverId;
        const server = sourceServerId ? serverVault.getServer(sourceServerId) : serverVault.getActiveServer();
        const baseUrl = server?.url || (import.meta.env.VITE_API_BASE_URL as string | undefined)?.replace(/\/api\/?$/, '') || '';
        const serverId = server?.id;

        musicService.extendRadio(radioSeed, excludeIds, 25, serverId)
            .then(result => {
                if (result.tracks.length === 0) return;
                const newItems: PlayableMedia[] = result.tracks.map(t => ({
                    id: t.id,
                    title: t.title,
                    subtitle: trackSubtitle(t.artist, t.albumTitle),
                    ...songCredits(t.artist, t.albumTitle),
                    posterUrl: t.albumArtworkUrl ?? undefined,
                    streamUrl: musicService.getTrackStreamUrl(t.id, baseUrl, audioQualityStore.get()),
                    serverId,
                    container: 'audio',
                    playbackContextType: 'Music'
                }));
                setQueue(prev => {
                    const merged = [...prev, ...newItems];
                    queueRef.current = merged;
                    linearQueueRef.current = merged;
                    return merged;
                });
            })
            .catch(err => {
                console.error('Radio extend failed', err);
            })
            .finally(() => {
                radioExtendingRef.current = false;
            });
    }, [queueIndex, queue, radioSeed]);

    const toggleShuffle = useCallback(() => {
        setIsShuffled(prev => {
            const next = !prev;
            const q = queueRef.current;
            const idx = queueIndexRef.current;
            if (q.length === 0) return next;

            const current = q[idx];
            if (next) {
                if (linearQueueRef.current.length === 0) {
                    linearQueueRef.current = [...q];
                }
                const rest = q.filter((_, i) => i !== idx);
                for (let i = rest.length - 1; i > 0; i--) {
                    const j = Math.floor(Math.random() * (i + 1));
                    [rest[i], rest[j]] = [rest[j], rest[i]];
                }
                const shuffled = [current, ...rest];
                setQueue(shuffled);
                setQueueIndex(0);
                queueRef.current = shuffled;
                queueIndexRef.current = 0;
            } else {
                const linear = linearQueueRef.current.length > 0 ? linearQueueRef.current : q;
                const newIdx = Math.max(0, linear.findIndex(i => i.id === current.id));
                setQueue(linear);
                setQueueIndex(newIdx);
                queueRef.current = linear;
                queueIndexRef.current = newIdx;
            }
            return next;
        });
    }, []);

    const cycleRepeatMode = useCallback(() => {
        setRepeatMode(prev => prev === 'off' ? 'all' : prev === 'all' ? 'one' : 'off');
    }, []);

    const addToQueue = useCallback((items: PlayableMedia[]) => {
        if (items.length === 0) return;
        const q = queueRef.current;
        if (q.length === 0) {
            takeBackPlayback(items[0].playbackContextType);
            const newQueue = [...items];
            setQueue(newQueue);
            setQueueIndex(0);
            queueRef.current = newQueue;
            queueIndexRef.current = 0;
            linearQueueRef.current = [...newQueue];
            playMediaRef.current(newQueue[0]);
            return;
        }
        const newQueue = [...q, ...items];
        setQueue(newQueue);
        queueRef.current = newQueue;
        if (linearQueueRef.current.length > 0) {
            linearQueueRef.current = [...linearQueueRef.current, ...items];
        }
    }, [takeBackPlayback]);

    const playNext = useCallback((items: PlayableMedia[]) => {
        if (items.length === 0) return;
        const q = queueRef.current;
        const idx = queueIndexRef.current;
        if (q.length === 0) {
            takeBackPlayback(items[0].playbackContextType);
            const newQueue = [...items];
            setQueue(newQueue);
            setQueueIndex(0);
            queueRef.current = newQueue;
            queueIndexRef.current = 0;
            linearQueueRef.current = [...newQueue];
            playMediaRef.current(newQueue[0]);
            return;
        }
        const newQueue = [...q.slice(0, idx + 1), ...items, ...q.slice(idx + 1)];
        setQueue(newQueue);
        queueRef.current = newQueue;
        if (linearQueueRef.current.length > 0) {
            const linearIdx = Math.max(0, linearQueueRef.current.findIndex(i => i.id === q[idx].id));
            linearQueueRef.current = [
                ...linearQueueRef.current.slice(0, linearIdx + 1),
                ...items,
                ...linearQueueRef.current.slice(linearIdx + 1)
            ];
        }
    }, [takeBackPlayback]);

    const jumpToQueueIndex = useCallback((idx: number) => {
        const q = queueRef.current;
        if (idx < 0 || idx >= q.length) return;
        takeBackPlayback();
        setQueueIndex(idx);
        queueIndexRef.current = idx;
        playMediaRef.current(q[idx]);
    }, [takeBackPlayback]);

    const nextTrack = useCallback(() => {
        const q = queueRef.current;
        const idx = queueIndexRef.current;
        if (q.length === 0) return;
        if (idx < q.length - 1) {
            const newIndex = idx + 1;
            takeBackPlayback();
            setQueueIndex(newIndex);
            queueIndexRef.current = newIndex;
            playMediaRef.current(q[newIndex]);
        } else if (repeatModeRef.current === 'all') {
            takeBackPlayback();
            setQueueIndex(0);
            queueIndexRef.current = 0;
            playMediaRef.current(q[0]);
        } else {
            setQueue([]);
            setQueueIndex(0);
            queueRef.current = [];
            queueIndexRef.current = 0;
            if (videoRef.current) {
                videoRef.current.pause();
            }
            showPlaying(false);
        }
    }, [takeBackPlayback, showPlaying]);

    const previousTrack = useCallback(() => {
        const q = queueRef.current;
        const idx = queueIndexRef.current;
        const video = videoRef.current;
        if (!video && idx <= 0) return;
        if (video && (timelineRef.current?.position ?? video.currentTime) > 3) {
            moveElement(video, 0);
            return;
        }
        if (idx > 0) {
            const newIndex = idx - 1;
            takeBackPlayback();
            setQueueIndex(newIndex);
            queueIndexRef.current = newIndex;
            playMediaRef.current(q[newIndex]);
        } else if (video) {
            moveElement(video, 0);
        }
    }, [takeBackPlayback, moveElement]);

    const hasNext = queue.length > 0 && queueIndex < queue.length - 1;
    const hasPrevious = queue.length > 0 && queueIndex > 0;

    const changeStreams = useCallback(async (videoTrackId: string, audioTrackId: string, subtitleTrackId: string, startAt?: number) => {
        const media = currentMediaRef.current;
        if (!media) return;
        const currentPos = startAt ?? readPlayback().position;
        const sourceServerId = media.serverId;

        if (sessionId) {
            try {
                const playback = readPlayback();
                await finishStreamSession(sessionId, currentPos, playback.duration, pingsPaused(playback), sourceServerId);
            } catch (e) { console.error(e); }
        }

        try {
            const deviceId = localStorage.getItem(StorageKeys.deviceId) || 'unknown';
            const res = await streamingService.startSession(
                media.id,
                deviceId,
                currentPos,
                videoTrackId,
                audioTrackId,
                subtitleTrackId === 'none' ? undefined : subtitleTrackId,
                sourceServerId
            );

            const newMedia = {
                ...media,
                ...res,
                startPosition: currentPos
            };

            setSessionId(res.sessionId);
            setCurrentMedia(newMedia);
        } catch (e) {
            console.error("Failed to change streams", e);
            await dialog.alert("Failed to change streams.");
        }
    }, [sessionId, dialog, readPlayback]);

    const togglePlayPause = useCallback(() => {
        const transport = transportRef.current;
        if (transport) {
            if (isPlayingRef.current) transport.pause();
            else transport.play();
            return;
        }
        const video = videoRef.current;
        if (!video) return;
        if (isPlayingRef.current) {
            const wasRunning = isAudioRunning();
            video.pause();
            showStopped();
            endForPause(wasRunning);
            return;
        }
        takeBackPlayback();
        showPlaying(true);
        playIfWanted(video);
    }, [endForPause, takeBackPlayback, isAudioRunning, showStopped, showPlaying, playIfWanted]);

    useSignalREvent<{ sessionId: string, command: string, message?: string }>(
        "StreamCommandReceived",
        useCallback((payload) => {
            if (!sessionId || payload.sessionId !== sessionId) return;

            if (payload.command === 'play') {
                if (!isPlayingRef.current) togglePlayPause();
            } else if (payload.command === 'pause') {
                if (isPlayingRef.current) togglePlayPause();
            } else if (payload.command === 'stop') {
                closePlayer();
                setAdminMessage(payload.message || "The administrator has terminated your stream.");
            }
        }, [sessionId, closePlayer, togglePlayPause])
    );

    const seek = useCallback((time: number) => {
        const transport = transportRef.current;
        if (transport) {
            transport.seek(time);
            setCurrentTime(time);
            return;
        }
        if (videoRef.current) {
            moveElement(videoRef.current, time);
        }
    }, [moveElement]);

    const skipForward = useCallback((seconds: number = 30) => {
        const transport = transportRef.current;
        if (transport) {
            const target = transport.snapshot().position + seconds;
            transport.seek(target);
            setCurrentTime(target);
            return;
        }
        const video = videoRef.current;
        if (!video) return;
        moveElement(video, (timelineRef.current?.position ?? video.currentTime) + seconds);
    }, [moveElement]);

    const skipBackward = useCallback((seconds: number = 10) => {
        const transport = transportRef.current;
        if (transport) {
            const target = Math.max(0, transport.snapshot().position - seconds);
            transport.seek(target);
            setCurrentTime(target);
            return;
        }
        const video = videoRef.current;
        if (!video) return;
        moveElement(video, Math.max(0, (timelineRef.current?.position ?? video.currentTime) - seconds));
    }, [moveElement]);

    const setVolume = useCallback((vol: number) => {
        volumeRef.current = vol;
        setVolumeState(vol);
        applyOutputVolume();
    }, [applyOutputVolume]);

    const toggleFullscreen = useCallback(() => {
        setIsFullscreen(v => !v);
    }, []);

    const getAudioAnalyser = useCallback(() => audioAnalyserRef.current, []);

    useMediaSession({
        currentMedia,
        isPlaying,
        currentTime,
        duration,
        canGoNext: hasNext || (repeatMode === 'all' && queue.length > 0),
        togglePlayPause,
        seek,
        skipForward,
        skipBackward,
        nextTrack,
        previousTrack,
    });

    const contextValue = useMemo<PlayerContextType>(() => ({
        currentMedia,
        isPlaying,
        isMinimized,
        volume,
        sessionId,
        playMedia,
        playQueue,
        addToQueue,
        playNext,
        nextTrack,
        previousTrack,
        jumpToQueueIndex,
        hasNext,
        hasPrevious,
        queue,
        queueIndex,
        isShuffled,
        toggleShuffle,
        repeatMode,
        cycleRepeatMode,
        togglePlayPause,
        seek,
        skipForward,
        skipBackward,
        setMinimized: setIsMinimized,
        isFullscreen,
        toggleFullscreen,
        setFullscreen: setIsFullscreen,
        closePlayer,
        setVolume,
        changeStreams,
        videoRef,
        radioSeed,
        radioLabel,
        startRadio,
        getAudioAnalyser,
        playIfWanted,
        holdPlayWish,
    }), [
        currentMedia,
        isPlaying,
        isMinimized,
        volume,
        sessionId,
        playMedia,
        playQueue,
        addToQueue,
        playNext,
        nextTrack,
        previousTrack,
        jumpToQueueIndex,
        hasNext,
        hasPrevious,
        queue,
        queueIndex,
        isShuffled,
        toggleShuffle,
        repeatMode,
        cycleRepeatMode,
        togglePlayPause,
        seek,
        skipForward,
        skipBackward,
        isFullscreen,
        toggleFullscreen,
        closePlayer,
        setVolume,
        changeStreams,
        radioSeed,
        radioLabel,
        startRadio,
        getAudioAnalyser,
        playIfWanted,
        holdPlayWish,
    ]);

    const transportHost = useMemo<PlaybackTransportHost>(() => ({ attachTransport, attachTimeline }), [attachTransport, attachTimeline]);

    const coversPage = playerCoversPage({ currentMedia, isMinimized, isFullscreen });

    const timeValue = useMemo<PlayerTimeContextType>(() => ({
        currentTime,
        duration,
    }), [currentTime, duration]);

    return (
        <PlayerContext.Provider value={contextValue}>
            <PlayerTimeContext.Provider value={timeValue}>
                <PlaybackTransportContext.Provider value={transportHost}>
                    <SleepTimerContext.Provider value={sleepTimerValue}>
                        <PlayerCoversPageContext.Provider value={coversPage}>
                            {children}
                        </PlayerCoversPageContext.Provider>
                    </SleepTimerContext.Provider>
                </PlaybackTransportContext.Provider>
                <audio ref={preloadAudioRef} preload="auto" style={{ display: 'none' }} muted />


                {adminMessage && (
                    <div data-vora-client="" className="vora-scrim fixed inset-0 z-[210] flex items-center justify-center bg-[var(--vora-bg-overlay)] backdrop-blur-sm p-4 transition-opacity">
                        <div role="dialog" aria-modal="true" className="vora-panel border-[var(--vora-border-subtle)] rounded-[var(--vora-shape-dialog)] shadow-[var(--vora-shadow-overlay)] max-w-sm w-full p-6 text-center transform transition-all scale-100">
                            <div className="w-16 h-16 bg-[var(--vora-danger-soft)] text-[var(--vora-danger-500)] rounded-full flex items-center justify-center mx-auto mb-4 border border-[var(--vora-danger-text)]/50 shadow-[inset_0_2px_4px_color-mix(in_srgb,var(--vora-bg-canvas)_35%,transparent)]">
                                <svg className="w-8 h-8" fill="currentColor" viewBox="0 0 20 20">
                                    <path fillRule="evenodd" d="M10 18a8 8 0 100-16 8 8 0 000 16zM8.707 7.293a1 1 0 00-1.414 1.414L8.586 10l-1.293 1.293a1 1 0 101.414 1.414L10 11.414l1.293 1.293a1 1 0 001.414-1.414L11.414 10l1.293-1.293a1 1 0 00-1.414-1.414L10 8.586 8.707 7.293z" clipRule="evenodd" />
                                </svg>
                            </div>
                            <h2 className="text-2xl font-bold text-[var(--vora-text-primary)] mb-2 tracking-tight">Stream Terminated</h2>
                            <p className="text-[var(--vora-text-muted)] mb-8 text-sm leading-relaxed px-2">
                                {adminMessage}
                            </p>
                            <Button variant="secondary" size="md"
                                onClick={() => setAdminMessage(null)}
                                className="w-full"
                            >
                                Dismiss
                            </Button>
                        </div>
                    </div>
                )}
            </PlayerTimeContext.Provider>
        </PlayerContext.Provider>
    );
}
