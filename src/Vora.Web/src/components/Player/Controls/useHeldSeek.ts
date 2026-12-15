import { useRef, useState, type ChangeEvent, type KeyboardEvent } from 'react';
import { formatPlaybackTime } from '../../../utils/playbackTime';

interface HeldSeekOptions {
    mediaKey: string;
    currentTime: number;
    max: number;
    onSeek: (seconds: number) => void;
    arrowStepSeconds?: (direction: -1 | 1) => number;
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

interface Hold {
    mediaKey: string;
    seconds: number;
}

export function useHeldSeek({ mediaKey, currentTime, max, onSeek, arrowStepSeconds }: HeldSeekOptions): HeldSeek {
    const heldRef = useRef<Hold | null>(null);
    const pressedOn = useRef<string | null>(null);
    const droppedPress = useRef(false);
    const pointerDown = useRef(false);
    const keyDown = useRef(false);
    const [held, setHeld] = useState<Hold | null>(null);

    const hold = (next: Hold | null) => {
        heldRef.current = next;
        setHeld(next);
    };

    const heldHere = (value: Hold | null) => (value !== null && value.mediaKey === mediaKey ? value.seconds : null);

    const press = () => {
        if (pointerDown.current || keyDown.current) return;
        pressedOn.current = mediaKey;
        droppedPress.current = false;
    };

    const release = () => {
        if (!pointerDown.current && !keyDown.current) {
            if (pressedOn.current !== null && pressedOn.current !== mediaKey) {
                droppedPress.current = true;
                setTimeout(() => { droppedPress.current = false; }, 0);
            }
            pressedOn.current = null;
        }
        const last = heldRef.current;
        if (last === null) return;
        hold(null);
        if (last.mediaKey === mediaKey) onSeek(last.seconds);
    };

    const position = heldHere(held) ?? currentTime;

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
                if (pointerDown.current || keyDown.current) {
                    if (pressedOn.current === mediaKey) hold({ mediaKey, seconds });
                    return;
                }
                if (!droppedPress.current) onSeek(seconds);
            },
            onPointerDown: () => {
                press();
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
                press();
                keyDown.current = true;
                const direction = arrowDirection(event);
                if (direction === 0 || !arrowStepSeconds || !(max > 0)) return;
                event.preventDefault();
                if (pressedOn.current !== mediaKey) return;
                const from = heldHere(heldRef.current) ?? currentTime;
                hold({ mediaKey, seconds: Math.min(max, Math.max(0, from + direction * arrowStepSeconds(direction))) });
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
