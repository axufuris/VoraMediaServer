import { useEffect, useRef, type RefObject } from 'react';

const SILENCE_LEVEL = 0.008;
const SILENCE_MS = 450;
const CHECK_MS = 50;
const SILENCE_SPEED_UP = 2.5;
const MAX_RATE = 6;

interface VoiceGraph {
    context: AudioContext;
    analyser: AnalyserNode;
    setBoost: (on: boolean) => void;
}

function buildGraph(element: HTMLMediaElement): VoiceGraph | null {
    if (typeof AudioContext === 'undefined') return null;
    const context = new AudioContext();
    const source = context.createMediaElementSource(element);
    const analyser = context.createAnalyser();
    analyser.fftSize = 1024;
    source.connect(analyser);

    const rumble = context.createBiquadFilter();
    rumble.type = 'highpass';
    rumble.frequency.value = 90;
    const presence = context.createBiquadFilter();
    presence.type = 'peaking';
    presence.frequency.value = 2500;
    presence.Q.value = 0.9;
    presence.gain.value = 4;
    const compressor = context.createDynamicsCompressor();
    compressor.threshold.value = -32;
    compressor.knee.value = 20;
    compressor.ratio.value = 5;
    compressor.attack.value = 0.005;
    compressor.release.value = 0.2;
    const makeUp = context.createGain();
    makeUp.gain.value = 1.5;
    rumble.connect(presence);
    presence.connect(compressor);
    compressor.connect(makeUp);
    makeUp.connect(context.destination);

    source.connect(context.destination);
    let boosted = false;
    return {
        context,
        analyser,
        setBoost: on => {
            if (on === boosted) return;
            boosted = on;
            if (on) {
                source.disconnect(context.destination);
                source.connect(rumble);
            } else {
                source.disconnect(rumble);
                source.connect(context.destination);
            }
        },
    };
}

interface VoiceProcessingArgs {
    videoRef: RefObject<HTMLVideoElement | null>;
    boostVoices: boolean;
    skipSilence: boolean;
    isPlaying: boolean;
    speed: number;
}

export function useVoiceProcessing({ videoRef, boostVoices, skipSilence, isPlaying, speed }: VoiceProcessingArgs) {
    const graphRef = useRef<VoiceGraph | null>(null);
    const wanted = boostVoices || skipSilence;

    useEffect(() => {
        const element = videoRef.current;
        if (!element || (!wanted && !graphRef.current)) return;
        graphRef.current ??= buildGraph(element);
        graphRef.current?.setBoost(boostVoices);
    }, [videoRef, wanted, boostVoices]);

    useEffect(() => {
        if (isPlaying && graphRef.current?.context.state === 'suspended') {
            graphRef.current.context.resume().catch(() => { });
        }
    }, [isPlaying, wanted]);

    useEffect(() => () => {
        graphRef.current?.context.close().catch(() => { });
        graphRef.current = null;
    }, []);

    useEffect(() => {
        const element = videoRef.current;
        const analyser = graphRef.current?.analyser;
        if (!element || !analyser || !skipSilence || !isPlaying) return;
        const samples = new Float32Array(analyser.fftSize);
        let quietSince: number | null = null;
        const timer = window.setInterval(() => {
            if (document.hidden) {
                quietSince = null;
                if (element.playbackRate !== speed) element.playbackRate = speed;
                return;
            }
            analyser.getFloatTimeDomainData(samples);
            let sum = 0;
            for (const sample of samples) sum += sample * sample;
            const quiet = Math.sqrt(sum / samples.length) < SILENCE_LEVEL;
            const now = performance.now();
            quietSince = quiet ? quietSince ?? now : null;
            const rate = quietSince !== null && now - quietSince >= SILENCE_MS ? Math.min(MAX_RATE, speed * SILENCE_SPEED_UP) : speed;
            if (element.playbackRate !== rate) element.playbackRate = rate;
        }, CHECK_MS);
        return () => {
            window.clearInterval(timer);
            element.playbackRate = speed;
        };
    }, [videoRef, skipSilence, isPlaying, speed]);
}
