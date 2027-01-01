import { useEffect, useMemo, useRef, useState } from 'react';
import type Hls from 'hls.js';
import { usePlayer } from '../../contexts/usePlayer';
import { loadHls } from '../../utils/loadHls';
import type { ReadAlongPlayer } from './BookReader';

const BEFORE = 1;

interface Sound {
    playFrom: (seconds: number) => void;
    toggle: () => void;
    pause: () => void;
}

export function useOwnNarration(address: string | null, onFailed: () => void): ReadAlongPlayer | undefined {
    const { isPlaying: otherPlays, togglePlayPause } = usePlayer();
    const sound = useRef<Sound | null>(null);
    const [seconds, setSeconds] = useState(0);
    const [playing, setPlaying] = useState(false);
    const [started, setStarted] = useState(false);
    const failed = useRef(onFailed);
    useEffect(() => { failed.current = onFailed; }, [onFailed]);

    useEffect(() => {
        if (!address) return;
        const audio = new Audio();
        let hls: Hls | null = null;
        let live = true;
        let loading = false;
        let target = 0;

        const fail = () => {
            if (!live || !loading) return;
            loading = false;
            hls?.destroy();
            hls = null;
            setStarted(false);
            setPlaying(false);
            failed.current();
        };
        const play = () => void audio.play().catch((error: Error) => {
            if (error.name === 'NotAllowedError') setPlaying(false);
        });
        const begin = () => {
            audio.currentTime = target;
            play();
        };
        const load = async () => {
            const HlsClass = await loadHls();
            if (!live) return;
            if (!HlsClass.isSupported()) {
                audio.src = address;
                return;
            }
            hls = new HlsClass({ startPosition: target });
            hls.on(HlsClass.Events.ERROR, (_event, data) => { if (data.fatal) fail(); });
            hls.loadSource(address);
            hls.attachMedia(audio);
        };
        const on = { loadedmetadata: begin, error: fail, play: () => setPlaying(true), pause: () => setPlaying(false),
            timeupdate: () => { if (!audio.seeking && audio.currentTime >= target - BEFORE) setSeconds(audio.currentTime); } };
        for (const [name, listener] of Object.entries(on)) audio.addEventListener(name, listener);

        sound.current = {
            playFrom: from => {
                target = from;
                setSeconds(from);
                setStarted(true);
                if (loading) {
                    if (audio.readyState > 0) begin();
                    return;
                }
                loading = true;
                setPlaying(true);
                load().catch(fail);
            },
            toggle: () => (audio.paused ? play() : audio.pause()),
            pause: () => audio.pause(),
        };
        return () => {
            live = false;
            sound.current = null;
            for (const [name, listener] of Object.entries(on)) audio.removeEventListener(name, listener);
            audio.pause();
            hls?.destroy();
            audio.removeAttribute('src');
            setStarted(false);
            setPlaying(false);
        };
    }, [address]);

    useEffect(() => {
        if (otherPlays) sound.current?.pause();
    }, [otherPlays]);

    return useMemo(() => {
        if (!address) return undefined;
        const quietly = (work: () => void) => {
            if (otherPlays) togglePlayPause();
            work();
        };
        const playFrom = (from: number) => quietly(() => sound.current?.playFrom(from));
        return {
            seconds, playing, started,
            onToggle: from => (from === undefined ? quietly(() => sound.current?.toggle()) : playFrom(from)),
            onSeek: playFrom,
        };
    }, [address, otherPlays, playing, seconds, started, togglePlayPause]);
}
