import { useEffect, useRef } from 'react';
import type { ContentsEntry } from '../../reader/bookMap';
import MenuItem from '../Client/Primitives/MenuItem';
import ReaderPanel from './ReaderPanel';

interface ReaderContentsPanelProps {
    contents: ContentsEntry[];
    current: number;
    onPick: (entry: ContentsEntry) => void;
    onStart: () => void;
    onClose: () => void;
}

export default function ReaderContentsPanel({ contents, current, onPick, onStart, onClose }: ReaderContentsPanelProps) {
    const currentRef = useRef<HTMLButtonElement>(null);

    useEffect(() => {
        currentRef.current?.scrollIntoView?.({ block: 'center' });
    }, []);

    return (
        <ReaderPanel title="Contents" onClose={onClose}>
            <ul className="overflow-y-auto pb-3">
                <li><MenuItem type="button" tone="muted" onClick={onStart}>Go to the start</MenuItem></li>
                {contents.map((entry, index) => (
                    <li key={`${entry.href} ${index}`}>
                        <MenuItem
                            ref={index === current ? currentRef : undefined}
                            type="button"
                            tone={index === current ? 'accent' : 'default'}
                            aria-current={index === current ? 'location' : undefined}
                            className={index === current ? 'font-bold' : ''}
                            style={{ paddingInlineStart: `${1 + Math.min(entry.depth, 4)}rem` }}
                            onClick={() => onPick(entry)}
                        >
                            {entry.title}
                        </MenuItem>
                    </li>
                ))}
            </ul>
        </ReaderPanel>
    );
}
