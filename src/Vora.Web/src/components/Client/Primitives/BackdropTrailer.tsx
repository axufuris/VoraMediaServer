import { useEffect, useRef, useState } from 'react';
import type Hls from 'hls.js';
import { streamingService } from '../../../api/Streaming/streamingService';
import { loadHls } from '../../../utils/loadHls';
import { safeMediaUrl } from '../../../utils/safeUrl';

export const BACKDROP_TRAILER_FADE_MS = 2400;
const START_DELAY_MS = 2000;
const PING_INTERVAL_MS = 10000;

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
// actually playing, and fades back out to the image before its last frame.
// Muted, because a browser only starts a video by itself without sound.
export default function BackdropTrailer({ extraId, serverId, active }: BackdropTrailerProps) {
    const videoRef = useRef<HTMLVideoElement | null>(null);
    const spentRef = useRef(false);
    const [visible, setVisible] = useState(false);

    useEffect(() => {
        const video = videoRef.current;
        if (!active || spentRef.current || !video || prefersReducedMotion()) return;

        let cancelled = false;
        let hls: Hls | null = null;
        let sessionId: string | null = null;
        let pingTimer: number | undefined;
        const listeners = new AbortController();
        video.muted = true;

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
            setVisible(false);
            endSession();
        };

        const fadeOutBeforeEnd = () => {
            const left = video.duration - video.currentTime;
            if (Number.isFinite(left) && left <= BACKDROP_TRAILER_FADE_MS / 1000) setVisible(false);
        };

        video.addEventListener('playing', () => {
            spentRef.current = true;
            setVisible(true);
        }, { signal: listeners.signal });
        video.addEventListener('timeupdate', fadeOutBeforeEnd, { signal: listeners.signal });
        video.addEventListener('ended', finish, { signal: listeners.signal });
        video.addEventListener('error', finish, { signal: listeners.signal });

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
                video.play().catch(finish);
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
                    video.play().catch(finish);
                });
                instance.loadSource(url);
                instance.attachMedia(video);
            } else if (video.canPlayType('application/vnd.apple.mpegurl')) {
                video.src = url;
                video.play().catch(finish);
            } else {
                finish();
            }
        };

        const startTimer = window.setTimeout(() => {
            begin().catch(finish);
        }, START_DELAY_MS);

        return () => {
            cancelled = true;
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
            muted
            playsInline
            preload="none"
            disablePictureInPicture
            aria-hidden="true"
            tabIndex={-1}
            className="absolute inset-0 h-full w-full object-cover"
            style={{
                objectPosition: 'center 20%',
                opacity: visible && active ? 1 : 0,
                transition: `opacity ${BACKDROP_TRAILER_FADE_MS}ms ease-in-out`,
            }}
        />
    );
}
