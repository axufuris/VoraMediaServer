import { useEffect, useRef, useState } from 'react';
import type Hls from 'hls.js';
import { streamingService } from '../../../api/Streaming/streamingService';
import { loadHls } from '../../../utils/loadHls';
import { safeMediaUrl } from '../../../utils/safeUrl';

export const BACKDROP_TRAILER_FADE_IN_MS = 3000;
export const BACKDROP_TRAILER_FADE_OUT_MS = 4000;
const START_DELAY_MS = 2000;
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

interface BackdropTrailerProps {
    extraId: string;
    serverId?: string;
    // False while something else has the screen (the player, a trailer
    // overlay). Turning it off stops the trailer for good: it plays once.
    active: boolean;
}

const prefersReducedMotion = () =>
    typeof window.matchMedia === 'function' && window.matchMedia('(prefers-reduced-motion: reduce)').matches;

// A title's own trailer file, played once in place of the hero's backdrop
// image. It sits inside the backdrop's masks, so it dissolves into the page at
// the same edges the image does. It fades in slowly over the image once it is
// actually playing, its sound rising with it, and a few seconds before its end
// fades back out to the image, its sound falling with it. It starts with
// sound; a browser that refuses a video starting by itself with sound gets it
// muted instead.
export default function BackdropTrailer({ extraId, serverId, active }: BackdropTrailerProps) {
    const videoRef = useRef<HTMLVideoElement | null>(null);
    const spentRef = useRef(false);
    const [fade, setFade] = useState<Fade>('hidden');

    useEffect(() => {
        const video = videoRef.current;
        if (!active || spentRef.current || !video || prefersReducedMotion()) return;

        let cancelled = false;
        let hls: Hls | null = null;
        let sessionId: string | null = null;
        let pingTimer: number | undefined;
        let stopRamp: () => void = () => undefined;
        const listeners = new AbortController();
        video.muted = false;
        video.volume = 0;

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
            if (cancelled) return;
            spentRef.current = true;
            stopRamp();
            setFade('hidden');
            endSession();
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
            spentRef.current = true;
            if (shown) return;
            shown = true;
            setFade('in');
            rampTo(1, BACKDROP_TRAILER_FADE_IN_MS);
        }, { signal: listeners.signal });
        video.addEventListener('timeupdate', fadeOutBeforeEnd, { signal: listeners.signal });
        video.addEventListener('ended', finish, { signal: listeners.signal });
        video.addEventListener('error', finish, { signal: listeners.signal });

        const play = () => {
            video.play().catch((error: unknown) => {
                if (cancelled || !isAutoplayRefusal(error) || video.muted) { finish(); return; }
                video.muted = true;
                video.play().catch(finish);
            });
        };

        const begin = async () => {
            const session = await streamingService.startInPageExtraSession(extraId, serverId);
            if (cancelled) {
                streamingService.stopSession(session.sessionId, serverId).catch(() => undefined);
                return;
            }
            sessionId = session.sessionId;
            pingTimer = window.setInterval(() => {
                if (!sessionId) return;
                streamingService.pingSession(sessionId, video.currentTime, video.duration, video.paused, serverId).catch(() => undefined);
            }, PING_INTERVAL_MS);

            const url = safeMediaUrl(session.streamUrl);
            if (!url) { finish(); return; }

            const isHls = session.container === 'hls' || session.strategy === 'Transcode' || url.includes('.m3u8');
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

        const startTimer = window.setTimeout(() => {
            begin().catch(finish);
        }, START_DELAY_MS);

        return () => {
            cancelled = true;
            stopRamp();
            window.clearTimeout(startTimer);
            listeners.abort();
            endSession();
            hls?.destroy();
            video.pause();
            video.removeAttribute('src');
            video.load();
        };
    }, [active, extraId, serverId]);

    return (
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
    );
}
