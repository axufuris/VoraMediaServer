import { useEffect, useRef } from 'react';
import { revealInRow } from '../../../utils/revealInRow';
import Chip from './Chip';
import ScrollStrip from './ScrollStrip';

export interface Pill {
    key: string;
    label: string;
    current: boolean;
    onPick?: () => void;
    title?: string;
    name?: string;
}

export default function PillNav({ label, pills }: { label: string; pills: Pill[] }) {
    const rowRef = useRef<HTMLDivElement>(null);
    const currentKey = pills.find(pill => pill.current)?.key;

    useEffect(() => {
        const row = rowRef.current;
        const current = row?.querySelector<HTMLElement>('[aria-current="page"]');
        if (row && current) revealInRow(row, current, 44);
    }, [currentKey, pills.length]);

    return (
        <ScrollStrip ref={rowRef} role="navigation" aria-label={label} className="vora-row-under-nav flex gap-2 pb-1">
            {pills.map(pill => (
                <Chip size="lg" selected={pill.current}
                    key={pill.key}
                    type="button"
                    className="shrink-0"
                    aria-current={pill.current ? 'page' : undefined}
                    title={pill.title}
                    aria-label={pill.name}
                    onClick={() => { if (!pill.current) pill.onPick?.(); }}
                >
                    {pill.label}
                </Chip>
            ))}
        </ScrollStrip>
    );
}
