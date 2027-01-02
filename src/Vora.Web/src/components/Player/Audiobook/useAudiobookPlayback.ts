import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import type Hls from 'hls.js';
import { bookService, type BookChapter, type BookDetails } from '../../../api/Books/bookService';
import { readingActivityService } from '../../../api/Books/readingActivityService';
import { usePlayer, usePlayerTime, type PlayableMedia, type PlayWishHold } from '../../../contexts/usePlayer';
import { usePlaybackTransportHost } from '../../../contexts/usePlaybackTransport';
import { useSleepTimer } from '../../../contexts/useSleepTimer';
import { streamQualityOf, useAudiobookSettings } from '../../../utils/audiobookSettings';
import { chapterAt, clampSpeed, resumeAfterPause } from '../../../utils/bookProgress';
import { loadHls } from '../../../utils/loadHls';
import { parseServerDate } from '../../../utils/serverTime';
import { announceSavedPlace } from '../../Books/savedPlace';
import { BookParts } from './bookParts';
import { useVoiceProcessing } from './useVoiceProcessing';

const SAVE_EVERY_MS = 15_000;
const RETRY_WAIT_MS = 15_000;
const RESTART_CHAPTER_AFTER = 5;
const PLAYED_THROUGH_SECONDS = 4;

export const BOOK_ERROR = 'This book could not be played. Its files may be missing or the server may be offline.';

export interface AudiobookPlayback {
    chapters: BookChapter[];
    chapter?: BookChapter;
    position: number;
    length: number;
    speed: number;
    error: string | null;
    isLoading: boolean;
    hasEnded: boolean;
    stoppedByTimer: boolean;
    setSpeed: (speed: number) => void;
    seekTo: (seconds: number) => void;
    previousChapter: () => void;
    nextChapter: () => void;
    hasNextChapter: boolean;
}

function startingPlace(book: BookDetails, startAt: number | undefined, rewinds: boolean): number {
    if (startAt !== undefined) return startAt;
    const { positionSeconds, isFinished, lastListenedAt } = book.state;
    if (isFinished) return 0;
    const last = lastListenedAt ? parseServerDate(lastListenedAt) : null;
    return rewinds && last ? resumeAfterPause(positionSeconds, Date.now() - last.getTime(), book.chapters) : positionSeconds;
}

export function useAudiobookPlayback(media: PlayableMedia): AudiobookPlayback {
    const { videoRef, isPlaying, seek, playIfWanted, holdPlayWish } = usePlayer();
    const { currentTime } = usePlayerTime();
    const { attachTimeline } = usePlaybackTransportHost();
    const { sleepTimer, cancelSleepTimer } = useSleepTimer();
    const settings = useAudiobookSettings();
    const { id: bookId, serverId, startPosition } = media;

    const [book, setBook] = useState<BookDetails | null>(null);
    const [speed, setSpeedState] = useState(1);
    const [error, setError] = useState<string | null>(null);
    const [isLoading, setIsLoading] = useState(true);
    const [attempt, setAttempt] = useState(0);
    const [ready, setReady] = useState(false);
    const [hasEnded, setHasEnded] = useState(false);
    const [stoppedByTimer, setStoppedByTimer] = useState(false);
    const timerRef = useRef({ sleepTimer, cancelSleepTimer });
    useEffect(() => { timerRef.current = { sleepTimer, cancelSleepTimer }; }, [sleepTimer, cancelSleepTimer]);

    const positionRef = useRef(0);
    const readyRef = useRef(false);
    const partsRef = useRef<BookParts | null>(null);
    const playedRef = useRef(false);
    const speedRef = useRef(1);
    const savedRef = useRef({ position: -1, speed: 1 });
    const pausedAtRef = useRef<number | null>(null);
    const retriedAtRef = useRef(-Infinity);
    const wishHoldRef = useRef<PlayWishHold | null>(null);
    const rewindsRef = useRef(settings.rewindAfterPause);
    useEffect(() => { rewindsRef.current = settings.rewindAfterPause; }, [settings.rewindAfterPause]);

    const save = useCallback(async (leaving = false): Promise<void> => {
        if (!playedRef.current) return;
        const position = positionRef.current;
        const saved = savedRef.current;
        if (Math.abs(saved.position - position) < 0.5 && saved.speed === speedRef.current) return;
        savedRef.current = { position, speed: speedRef.current };
        if (leaving) {
            bookService.saveProgressWhileLeaving(bookId, position, speedRef.current, serverId);
            return;
        }
        await bookService.saveProgress(bookId, position, speedRef.current, serverId)
            .then(state => announceSavedPlace({ state, serverId }))
            .catch(failure => {
                savedRef.current = saved;
                console.warn('Failed to save the place in the book', failure);
            });
    }, [bookId, serverId]);

    useEffect(() => {
        let current = true;
        bookService.getBook(bookId, serverId)
            .then(details => {
                if (!current) return;
                const startingSpeed = clampSpeed(details.state.playbackSpeed ?? 1);
                speedRef.current = startingSpeed;
                positionRef.current = startingPlace(details, startPosition, rewindsRef.current);
                savedRef.current = { position: positionRef.current, speed: startingSpeed };
                setSpeedState(startingSpeed);
                setBook(details);
            })
            .catch(failure => {
                if (!current) return;
                console.error('Failed to open the book', failure);
                setError(BOOK_ERROR);
                setIsLoading(false);
            });
        return () => { current = false; };
    }, [bookId, serverId, startPosition]);

    const streamQuality = streamQualityOf(settings.quality);
    useEffect(() => {
        const video = videoRef.current;
        if (!book || !video) return;
        let live = true;
        let hls: Hls | null = null;
        let detachParts: (() => void) | null = null;

        const stopWith = (message: string) => {
            wishHoldRef.current?.giveUp();
            wishHoldRef.current = null;
            setIsLoading(false);
            setError(message);
        };
        const fail = () => {
            if (!live) return;
            const now = Date.now();
            if (now - retriedAtRef.current < RETRY_WAIT_MS) {
                stopWith(BOOK_ERROR);
                const reason = video.error?.message || 'The audio stopped twice in a row.';
                readingActivityService.report({ kind: 'audio', message: reason, itemId: bookId, position: `${Math.round(positionRef.current)} seconds` }, serverId);
                return;
            }
            retriedAtRef.current = now;
            wishHoldRef.current = holdPlayWish(video);
            setAttempt(count => count + 1);
        };
        const begin = () => {
            if (!live) return;
            if (partsRef.current) partsRef.current.settle();
            else {
                const length = Number.isFinite(video.duration) && video.duration > 0 ? video.duration : book.lengthSeconds;
                const at = Math.min(positionRef.current, Math.max(0, length - 1));
                if (Math.abs(video.currentTime - at) > 0.25) video.currentTime = at;
            }
            video.defaultPlaybackRate = speedRef.current;
            video.playbackRate = speedRef.current;
            pausedAtRef.current = null;
            readyRef.current = true;
            setReady(true);
            wishHoldRef.current?.release();
            wishHoldRef.current = null;
            playIfWanted(video);
        };
        const forget = () => { readyRef.current = false; };

        video.addEventListener('loadedmetadata', begin);
        video.addEventListener('emptied', forget);
        video.addEventListener('error', fail);

        const attach = async () => {
            const stream = await bookService.getStream(bookId, streamQuality, serverId);
            if (!live) return;
            if (stream.parts && stream.parts.length > 1) {
                const parts = new BookParts(video, stream.parts, book.lengthSeconds);
                partsRef.current = parts;
                parts.seek(Math.min(positionRef.current, Math.max(0, book.lengthSeconds - 1)));
                detachParts = attachTimeline(parts);
                return;
            }
            if (stream.kind === 'File') {
                video.src = stream.url;
                return;
            }
            const HlsClass = await loadHls();
            if (!live) return;
            if (HlsClass.isSupported()) {
                hls = new HlsClass({ startPosition: positionRef.current });
                hls.on(HlsClass.Events.ERROR, (_event, data) => { if (data.fatal) fail(); });
                hls.loadSource(stream.url);
                hls.attachMedia(video);
            } else {
                video.src = stream.url;
            }
        };
        attach().catch(failure => {
            console.error('Failed to get the book’s audio', failure);
            fail();
        });

        return () => {
            live = false;
            readyRef.current = false;
            video.removeEventListener('loadedmetadata', begin);
            video.removeEventListener('emptied', forget);
            video.removeEventListener('error', fail);
            hls?.destroy();
            detachParts?.();
            partsRef.current = null;
            video.removeAttribute('src');
            video.load();
        };
    }, [book, bookId, serverId, streamQuality, attempt, videoRef, playIfWanted, holdPlayWish, attachTimeline]);

    useEffect(() => {
        const video = videoRef.current;
        if (!video || !book) return;
        const onTime = () => {
            if (readyRef.current && video.readyState > 0) positionRef.current = partsRef.current?.position ?? video.currentTime;
        };
        const onPlaying = () => {
            playedRef.current = true;
            setHasEnded(false);
            setIsLoading(false);
            setError(null);
        };
        const onPause = () => {
            if (video.ended) return;
            onTime();
            pausedAtRef.current = Date.now();
            save();
        };
        const onPlay = () => {
            const pausedAt = pausedAtRef.current;
            pausedAtRef.current = null;
            if (pausedAt === null || !rewindsRef.current || !readyRef.current) return;
            const parts = partsRef.current;
            const from = parts?.position ?? video.currentTime;
            const target = resumeAfterPause(from, Date.now() - pausedAt, book.chapters);
            if (from - target <= 0.5) return;
            positionRef.current = target;
            if (parts) parts.seek(target);
            else video.currentTime = target;
        };
        const onSeeked = () => {
            onTime();
            if (video.paused) pausedAtRef.current = null;
            save();
        };
        const onEnded = () => {
            const nextPart = partsRef.current?.next() ?? null;
            if (nextPart !== null) {
                positionRef.current = nextPart;
                return;
            }
            positionRef.current = book.lengthSeconds;
            const atChapterEnd = timerRef.current.sleepTimer?.kind === 'endOfTrack';
            if (atChapterEnd) timerRef.current.cancelSleepTimer();
            setStoppedByTimer(atChapterEnd);
            void save().then(() => { if (video.ended) setHasEnded(true); });
        };
        const onLeaving = () => save(true);
        const timer = window.setInterval(() => { if (!video.paused) save(); }, SAVE_EVERY_MS);

        video.addEventListener('timeupdate', onTime);
        video.addEventListener('playing', onPlaying);
        video.addEventListener('pause', onPause);
        video.addEventListener('play', onPlay);
        video.addEventListener('seeked', onSeeked);
        video.addEventListener('ended', onEnded);
        window.addEventListener('pagehide', onLeaving);
        return () => {
            window.clearInterval(timer);
            video.removeEventListener('timeupdate', onTime);
            video.removeEventListener('playing', onPlaying);
            video.removeEventListener('pause', onPause);
            video.removeEventListener('play', onPlay);
            video.removeEventListener('seeked', onSeeked);
            video.removeEventListener('ended', onEnded);
            window.removeEventListener('pagehide', onLeaving);
            save();
        };
    }, [book, save, videoRef]);

    const chapters = useMemo(() => book?.chapters ?? [], [book]);
    const [pendingPosition, setPendingPosition] = useState<number | null>(null);
    const position = pendingPosition ?? (ready ? currentTime : 0);
    const length = book?.lengthSeconds ?? 0;
    const chapter = chapterAt(chapters, position);
    const chapterIndex = chapter?.index;
    const passedRef = useRef<{ index: number; position: number } | null>(null);

    const seekTo = useCallback((seconds: number) => {
        const target = Math.max(0, length > 0 ? Math.min(seconds, length - 0.5) : seconds);
        passedRef.current = null;
        pausedAtRef.current = null;
        positionRef.current = target;
        setHasEnded(false);
        if (!readyRef.current) {
            setPendingPosition(target);
            return;
        }
        seek(target);
    }, [length, seek]);

    useEffect(() => {
        if (ready) queueMicrotask(() => setPendingPosition(null));
    }, [ready]);

    useEffect(() => {
        if (!ready || chapterIndex === undefined || !chapter) return;
        const passed = passedRef.current;
        passedRef.current = { index: chapterIndex, position: currentTime };
        if (!passed || passed.index === chapterIndex) return;
        save();
        const playedThrough = currentTime > passed.position && currentTime - passed.position < PLAYED_THROUGH_SECONDS * speed;
        if (sleepTimer?.kind !== 'endOfTrack' || !playedThrough) return;
        videoRef.current?.pause();
        seek(chapter.startSeconds);
        cancelSleepTimer();
    }, [ready, chapter, chapterIndex, currentTime, speed, sleepTimer, cancelSleepTimer, save, seek, videoRef]);

    const setSpeed = useCallback((next: number) => {
        const chosen = clampSpeed(next);
        speedRef.current = chosen;
        setSpeedState(chosen);
        const video = videoRef.current;
        if (video) {
            video.defaultPlaybackRate = chosen;
            video.playbackRate = chosen;
        }
        save();
    }, [save, videoRef]);

    const place = chapter ? chapters.indexOf(chapter) : -1;
    const hasNextChapter = place >= 0 && place < chapters.length - 1;
    const nextChapter = useCallback(() => {
        if (place >= 0 && place < chapters.length - 1) seekTo(chapters[place + 1].startSeconds);
    }, [chapters, place, seekTo]);
    const previousChapter = useCallback(() => {
        const current = chapters[place];
        if (!current) return;
        const restart = positionRef.current - current.startSeconds > RESTART_CHAPTER_AFTER || place === 0;
        seekTo(restart ? current.startSeconds : chapters[place - 1].startSeconds);
    }, [chapters, place, seekTo]);

    const jumpsRef = useRef({ nextChapter, previousChapter });
    useEffect(() => { jumpsRef.current = { nextChapter, previousChapter }; }, [nextChapter, previousChapter]);
    const canJump = chapters.length > 1;
    useEffect(() => {
        if (!canJump || typeof navigator === 'undefined' || !('mediaSession' in navigator)) return;
        const session = navigator.mediaSession;
        session.setActionHandler('previoustrack', () => jumpsRef.current.previousChapter());
        session.setActionHandler('nexttrack', () => jumpsRef.current.nextChapter());
        return () => {
            session.setActionHandler('previoustrack', null);
            session.setActionHandler('nexttrack', null);
        };
    }, [canJump]);

    useVoiceProcessing({ videoRef, boostVoices: settings.boostVoices, skipSilence: settings.skipSilence, isPlaying, speed });

    return { chapters, chapter, position, length, speed, error, isLoading, hasEnded, stoppedByTimer, setSpeed, seekTo, previousChapter, nextChapter, hasNextChapter };
}
