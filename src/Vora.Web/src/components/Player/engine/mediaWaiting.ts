export const WaitingCountsAfterMs = 2000;
export const StandingStillMs = 1000;

const HAVE_FUTURE_DATA = 3;

interface WaitWatch {
    since: number | null;
    position: number;
    movedAt: number;
}

const watches = new WeakMap<HTMLMediaElement, WaitWatch>();

function looksWaiting(media: HTMLMediaElement): boolean {
    return media.seeking || media.readyState < HAVE_FUTURE_DATA;
}

function notePosition(watch: WaitWatch, position: number, now: number): void {
    if (position === watch.position) return;
    watch.position = position;
    watch.movedAt = now;
}

function watchFor(media: HTMLMediaElement): WaitWatch {
    const existing = watches.get(media);
    if (existing) return existing;
    const now = Date.now();
    const watch: WaitWatch = { since: looksWaiting(media) ? now : null, position: media.currentTime || 0, movedAt: now };
    const startWaiting = () => { watch.since ??= Date.now(); };
    const stopWaiting = () => { watch.since = null; };
    media.addEventListener('waiting', startWaiting);
    media.addEventListener('seeking', startWaiting);
    media.addEventListener('playing', stopWaiting);
    media.addEventListener('seeked', stopWaiting);
    media.addEventListener('timeupdate', () => notePosition(watch, media.currentTime || 0, Date.now()));
    watches.set(media, watch);
    return watch;
}

export function watchWaiting(media: HTMLMediaElement): void {
    watchFor(media);
}

export function hasWaitedLongEnough(since: number | null, now: number): boolean {
    return since !== null && now - since >= WaitingCountsAfterMs;
}

export function isWaiting(media: HTMLMediaElement): boolean {
    const watch = watchFor(media);
    const now = Date.now();
    notePosition(watch, media.currentTime || 0, now);
    if (!looksWaiting(media)) {
        watch.since = null;
        return false;
    }
    watch.since ??= now;
    return hasWaitedLongEnough(watch.since, now) && now - watch.movedAt >= StandingStillMs;
}
