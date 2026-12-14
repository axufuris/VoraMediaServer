import { useRef, useState, type ChangeEvent, type KeyboardEvent } from 'react';
import { formatPlaybackTime } from '../../../utils/playbackTime';

interface HeldSeekOptions {
    currentTime: number;
    max: number;
    onSeek: (seconds: number) => void;
    arrowStepSeconds?: () => number;
}

export interface HeldSeekInput {
    type: 'range';
    min: number;
    max: number;
    step: 'any';
    value: number;
    'aria-valuetext': string;
    onChange: (event: ChangeEvent<HTMLInputElement>) => void;
    onPointerDown: () => void;
    onPointerUp: () => void;
    onPointerCancel: () => void;
    onKeyDown: (event: KeyboardEvent<HTMLInputElement>) => void;
    onKeyUp: () => void;
    onBlur: () => void;
}

export interface HeldSeek {
    position: number;
    input: HeldSeekInput;
}

export function useHeldSeek({ currentTime, max, onSeek, arrowStepSeconds }: HeldSeekOptions): HeldSeek {
    const heldRef = useRef<number | null>(null);
    const pointerDown = useRef(false);
    const keyDown = useRef(false);
    const [held, setHeld] = useState<number | null>(null);

    const hold = (seconds: number | null) => {
        heldRef.current = seconds;
        setHeld(seconds);
    };

    const release = () => {
        const seconds = heldRef.current;
        if (seconds === null) return;
        hold(null);
        onSeek(seconds);
    };

    const position = held ?? currentTime;

    return {
        position,
        input: {
            type: 'range',
            min: 0,
            max,
            step: 'any',
            value: position,
            'aria-valuetext': formatPlaybackTime(position),
            onChange: event => {
                const seconds = parseFloat(event.target.value);
                if (Number.isNaN(seconds)) return;
                if (pointerDown.current || keyDown.current) hold(seconds);
                else onSeek(seconds);
            },
            onPointerDown: () => {
                pointerDown.current = true;
            },
            onPointerUp: () => {
                pointerDown.current = false;
                release();
            },
            onPointerCancel: () => {
                pointerDown.current = false;
                release();
            },
            onKeyDown: event => {
                keyDown.current = true;
                const direction = arrowDirection(event);
                if (direction === 0 || !arrowStepSeconds || !(max > 0)) return;
                event.preventDefault();
                const from = heldRef.current ?? currentTime;
                hold(Math.min(max, Math.max(0, from + direction * arrowStepSeconds())));
            },
            onKeyUp: () => {
                keyDown.current = false;
                release();
            },
            onBlur: () => {
                pointerDown.current = false;
                keyDown.current = false;
                release();
            },
        },
    };
}

function arrowDirection(event: KeyboardEvent<HTMLInputElement>): -1 | 0 | 1 {
    if (event.altKey || event.ctrlKey || event.metaKey || event.shiftKey) return 0;
    if (event.key === 'ArrowRight') return 1;
    if (event.key === 'ArrowLeft') return -1;
    return 0;
}
