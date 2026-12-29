import { useEffect, useRef, useState, type ReactNode } from 'react';
import type Hls from 'hls.js';
import { streamingService } from '../../../api/Streaming/streamingService';
import { loadHls } from '../../../utils/loadHls';
import { safeMediaUrl } from '../../../utils/safeUrl';
import { StorageKeys } from '../../../utils/storageKeys';
import { HeroIconButton } from './DetailHero';
import { SoundOffIcon, SoundOnIcon } from './ActionIcons';
import { prefersReducedMotion } from '../../../utils/reducedMotion';
import { mediaElementSnapshot, pingsPaused } from '../../Player/engine/PlaybackEngine';

export const BACKDROP_TRAILER_FADE_IN_MS = 3000;
export const BACKDROP_TRAILER_FADE_OUT_MS = 4000;
export const BACKDROP_TRAILER_START_DELAY_MS = 2000;
export const BACKDROP_TRAILER_VISIBLE_SHARE = 0.5;

const readTrailerMuted = (): boolean => {
    try {
        return localStorage.getItem(StorageKeys.trailerMuted) === 'true';
    } catch {
        return false;
    }
};

const saveTrailerMuted = (muted: boolean) => {
    try {
        if (muted) localStorage.setItem(StorageKeys.trailerMuted, 'true');
        else localStorage.removeItem(StorageKeys.trailerMuted);
    } catch {
        return;
    }
};
const PING_INTERVAL_MS = 10000;
const VOLUME_STEP_MS = 50;

type Fade = 'hidden' | 'in' | 'out';

// Moves the volume to `target` in small steps over `ms`, so the sound rises
// and falls with the picture rather than cutting in. Returns a stop.
function rampVolume(video: HTMLVideoElement, target: number, ms: number): () => void {
    const from = video.volume;
    const steps = Math.max(1, Math.round(ms / VOLUME_STEP_MS));
    let step = 0;
    const timer = window.setInterval(() => {
        step += 1;
        video.volume = Math.min(1, Math.max(0, from + (target - from) * (step / steps)));
        if (step >= steps) window.clearInterval(timer);
    }, VOLUME_STEP_MS);
    return () => window.clearInterval(timer);
}

function isAutoplayRefusal(error: unknown): boolean {
    return error instanceof DOMException && error.name === 'NotAllowedError';
}

interface BackdropTrailerOptions {
    // The trailer file the server picked for the page (its own, or on a season
    // page its show's); none leaves the backdrop image alone.
    extraId?: string;
    serverId?: string;
    // False while something else has the screen or the sound: the player (a
    // video or music), Play starting, a trailer overlay. Once a trailer has
    // played, turning this off ends it for good: each trailer plays once while
    // the page is open, so going back to a page whose trailer played, or on to
    // one with the same trailer after it ended, keeps the image.
    active: boolean;
}

interface BackdropTrailer {
    // Goes inside the backdrop's masks, so the picture dissolves into the
    // page at the same edges the image does.
    video: ReactNode;
    // The mute button, while the trailer is showing. Outside the backdrop,
    // which is hidden from screen readers and takes no clicks.
    controls: ReactNode;
}

// A title's own trailer file, played once in place of the hero's backdrop
// image. It waits until the hero has been on screen for a moment, fades in
// slowly over the image once it is actually playing, its sound rising with it,
// and a few seconds before its end fades back out to the image, its sound
// falling with it. It pauses while the hero is scrolled off screen or the tab
// is hidden, and carries on when it is back. It starts with sound unless the
// viewer muted a trailer before: a mute holds on this browser, across pages and
// visits, until they unmute one. A browser that refuses a video starting by
// itself with sound gets it muted instead, without saving that as their choice. The server starts it only
// when it plays without a transcode (a preview), and never ends anything else
// playing on this device for it; otherwise the image stays.
export function useBackdropTrailer({ extraId, serverId, active }: BackdropTrailerOptions): BackdropTrailer {
    const videoRef = useRef<HTMLVideoElement | null>(null);
    const muteRef = useRef<HTMLDivElement | null>(null);
    const spentRef = useRef<Set<string>>(new Set());
    const [fade, setFade] = useState<Fade>('hidden');
    const [muted, setMuted] = useState(false);

    useEffect(() => {
        const video = videoRef.current;
        if (!extraId || !active || spentRef.current.has(extraId) || !video || prefersReducedMotion()) return;

        let cancelled = false;
        let started = false;
        let done = false;
        let hls: Hls | null = null;
        let sessionId: string | null = null;
        let pingTimer: number | undefined;
        let startTimer: number | undefined;
        let inView = typeof IntersectionObserver === 'undefined';
        let stopRamp: () => void = () => undefined;
        const listeners = new AbortController();
        const startMuted = readTrailerMuted();
        video.muted = startMuted;
        video.volume = 0;
        queueMicrotask(() => { if (!cancelled) setMuted(startMuted); });

        const onScreen = () => inView && document.visibilityState !== 'hidden';

        const rampTo = (target: number, ms: number) => {
            stopRamp();
            stopRamp = rampVolume(video, target, ms);
        };

        const endSession = () => {
            window.clearInterval(pingTimer);
            pingTimer = undefined;
            const ending = sessionId;
            sessionId = null;
            if (ending) streamingService.stopSession(ending, serverId).catch(() => undefined);
        };

        const finish = () => {
            if (cancelled || done) return;
            done = true;
            spentRef.current.add(extraId);
            stopRamp();
            if (muteRef.current?.contains(document.activeElement)) {
                muteRef.current.closest('header')?.querySelector<HTMLElement>('button:not([disabled])')?.focus();
            }
            setFade('hidden');
            endSession();
        };

        const play = () => {
            if (!onScreen()) return;
            video.play().catch((error: unknown) => {
                if (cancelled || !isAutoplayRefusal(error) || video.muted) { finish(); return; }
                video.muted = true;
                setMuted(true);
                video.play().catch(finish);
            });
        };

        let fadingOut = false;
        const fadeOutBeforeEnd = () => {
            const left = video.duration - video.currentTime;
            if (fadingOut || !Number.isFinite(left) || left > BACKDROP_TRAILER_FADE_OUT_MS / 1000) return;
            fadingOut = true;
            setFade('out');
            rampTo(0, Math.max(0, left * 1000));
        };

        let shown = false;
        video.addEventListener('playing', () => {
            spentRef.current.add(extraId);
            if (shown) return;
            shown = true;
            setFade('in');
            rampTo(1, BACKDROP_TRAILER_FADE_IN_MS);
        }, { signal: listeners.signal });
        video.addEventListener('timeupdate', fadeOutBeforeEnd, { signal: listeners.signal });
        video.addEventListener('ended', finish, { signal: listeners.signal });
        video.addEventListener('error', finish, { signal: listeners.signal });

        const begin = async () => {
            started = true;
            const session = await streamingService.startExtraPreview(extraId, serverId);
            if (cancelled) {
                if (session) streamingService.stopSession(session.sessionId, serverId).catch(() => undefined);
                return;
            }
            if (!session) { finish(); return; }
            sessionId = session.sessionId;
            pingTimer = window.setInterval(() => {
                if (!sessionId) return;
                streamingService.pingSession(sessionId, video.currentTime, video.duration, pingsPaused(mediaElementSnapshot(video)), serverId).catch(() => undefined);
            }, PING_INTERVAL_MS);

            const url = safeMediaUrl(session.streamUrl);
            if (!url) { finish(); return; }

            const isHls = session.container === 'hls' || url.includes('.m3u8');
            if (!isHls) {
                video.src = url;
                play();
                return;
            }

            const HlsClass = await loadHls();
            if (cancelled) return;
            if (HlsClass.isSupported()) {
                const instance = new HlsClass({ enableWorker: true });
                hls = instance;
                instance.on(HlsClass.Events.ERROR, (_, data) => {
                    if (data.fatal || data.response?.code === 410) {
                        instance.stopLoad();
                        finish();
                    }
                });
                instance.on(HlsClass.Events.MANIFEST_PARSED, () => {
                    play();
                });
                instance.loadSource(url);
                instance.attachMedia(video);
            } else if (video.canPlayType('application/vnd.apple.mpegurl')) {
                video.src = url;
                play();
            } else {
                finish();
            }
        };

        const followScreen = () => {
            if (cancelled || done) return;
            if (!started) {
                window.clearTimeout(startTimer);
                startTimer = undefined;
                if (onScreen()) startTimer = window.setTimeout(() => { begin().catch(finish); }, BACKDROP_TRAILER_START_DELAY_MS);
                return;
            }
            if (!onScreen()) video.pause();
            else if (video.paused && video.currentSrc) play();
        };

        const observer = typeof IntersectionObserver === 'undefined' ? null : new IntersectionObserver(entries => {
            const entry = entries[entries.length - 1];
            if (!entry) return;
            inView = entry.isIntersecting && entry.intersectionRatio >= BACKDROP_TRAILER_VISIBLE_SHARE;
            followScreen();
        }, { threshold: [0, BACKDROP_TRAILER_VISIBLE_SHARE, 1] });
        observer?.observe(video);
        document.addEventListener('visibilitychange', followScreen, { signal: listeners.signal });
        followScreen();

        return () => {
            cancelled = true;
            stopRamp();
            window.clearTimeout(startTimer);
            observer?.disconnect();
            listeners.abort();
            endSession();
            hls?.destroy();
            video.pause();
            video.removeAttribute('src');
            video.load();
            queueMicrotask(() => setFade('hidden'));
        };
    }, [active, extraId, serverId]);

    const toggleMute = () => {
        const video = videoRef.current;
        if (!video) return;
        video.muted = !video.muted;
        if (!video.muted && video.volume === 0) video.volume = 1;
        setMuted(video.muted);
        saveTrailerMuted(video.muted);
    };

    const showing = !!extraId && active && fade !== 'hidden';

    return {
        video: extraId ? (
            <video
                ref={videoRef}
                data-testid="backdrop-trailer"
                playsInline
                preload="none"
                disablePictureInPicture
                aria-hidden="true"
                tabIndex={-1}
                className="absolute inset-0 h-full w-full object-cover"
                style={{
                    objectPosition: 'center 20%',
                    opacity: fade === 'in' && active ? 1 : 0,
                    transition: `opacity ${fade === 'out' ? BACKDROP_TRAILER_FADE_OUT_MS : BACKDROP_TRAILER_FADE_IN_MS}ms ease-in-out`,
                }}
            />
        ) : null,
        controls: showing ? (
            <div ref={muteRef}>
                <HeroIconButton label="Mute trailer" active={muted} onClick={toggleMute}>
                    {muted ? <SoundOffIcon /> : <SoundOnIcon />}
                </HeroIconButton>
            </div>
        ) : null,
    };
}
