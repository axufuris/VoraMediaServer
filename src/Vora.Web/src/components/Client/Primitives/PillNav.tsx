import { useEffect, useRef } from 'react';
import { revealInRow } from '../../../utils/revealInRow';
import Chip from './Chip';

export interface Pill {
    key: string;
    label: string;
    current: boolean;
    onPick?: () => void;
    title?: string;
    name?: string;
}

export default function PillNav({ label, pills }: { label: string; pills: Pill[] }) {
    const rowRef = useRef<HTMLElement>(null);
    const currentKey = pills.find(pill => pill.current)?.key;

    useEffect(() => {
        const row = rowRef.current;
        const current = row?.querySelector<HTMLElement>('[aria-current="page"]');
        if (row && current) revealInRow(row, current);
    }, [currentKey, pills.length]);

    return (
        <nav ref={rowRef} aria-label={label} className="vora-row-under-nav flex gap-2 overflow-x-auto pb-1" style={{ scrollbarWidth: 'none' }}>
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
        </nav>
    );
}
