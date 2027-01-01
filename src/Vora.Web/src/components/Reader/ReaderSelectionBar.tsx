import { useLayoutEffect, useRef, useState } from 'react';
import type { MarkColor } from '../../reader/markColors';
import type { ReaderSelection } from '../../reader/readingTypes';
import Button from '../Client/Primitives/Button';
import MarkColorPicker from './MarkColorPicker';

const GAP = 12;

interface ReaderSelectionBarProps {
    selection: ReaderSelection;
    background: string;
    onHighlight: (color: MarkColor) => void;
    onLookUp?: () => void;
    onTranslate?: () => void;
    onNote: () => void;
    onCopy: () => void;
}

export default function ReaderSelectionBar({ selection, background, onHighlight, onLookUp, onTranslate, onNote, onCopy }: ReaderSelectionBarProps) {
    const barRef = useRef<HTMLDivElement>(null);
    const [at, setAt] = useState({ left: 0, top: 0 });
    const { left, top, width, height } = selection.box;

    useLayoutEffect(() => {
        const bar = barRef.current;
        if (!bar) return;
        const below = top + height + GAP;
        const fitsBelow = below + bar.offsetHeight + GAP <= window.innerHeight;
         
        setAt({
            left: Math.max(GAP, Math.min(window.innerWidth - bar.offsetWidth - GAP, left + width / 2 - bar.offsetWidth / 2)),
            top: fitsBelow ? below : Math.max(GAP, top - bar.offsetHeight - GAP),
        });
    }, [height, left, top, width]);

    return (
        <div
            ref={barRef}
            role="toolbar"
            aria-label="Selected text"
            style={at}
            onPointerDown={event => event.preventDefault()}
            className="vora-panel absolute z-[15] flex w-max max-w-[calc(100%-24px)] flex-wrap items-center gap-1 rounded-[var(--vora-shape-dialog)] p-1 text-[var(--vora-text-primary)]"
        >
            <MarkColorPicker background={background} labelFor={color => `Highlight in ${color.toLowerCase()}`} onPick={onHighlight} />
            {onLookUp && <Button type="button" variant="ghost" size="sm" onClick={onLookUp}>Look up</Button>}
            {onTranslate && <Button type="button" variant="ghost" size="sm" onClick={onTranslate}>Translate</Button>}
            <Button type="button" variant="ghost" size="sm" onClick={onNote}>Note</Button>
            <Button type="button" variant="ghost" size="sm" onClick={onCopy}>Copy</Button>
        </div>
    );
}
