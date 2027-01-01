import { useEffect, useRef, useState, type FormEvent } from 'react';
import type { ReaderMatch } from '../../reader/ReaderCore';
import Button from '../Client/Primitives/Button';
import { TextField } from '../Client/Primitives/Field';
import ReaderPanel from './ReaderPanel';

interface ReaderSearchPanelProps {
    search: (words: string) => AsyncGenerator<ReaderMatch>;
    onPick: (match: ReaderMatch) => void;
    onClose: () => void;
}

const MOST = 200;

export default function ReaderSearchPanel({ search, onPick, onClose }: ReaderSearchPanelProps) {
    const [words, setWords] = useState('');
    const [matches, setMatches] = useState<ReaderMatch[]>([]);
    const [state, setState] = useState<'idle' | 'looking' | 'done'>('idle');
    const turn = useRef(0);

    useEffect(() => () => { turn.current++; }, []);

    const look = async (event: FormEvent) => {
        event.preventDefault();
        const mine = ++turn.current;
        const found: ReaderMatch[] = [];
        setMatches([]);
        setState('looking');
        for await (const match of search(words)) {
            if (mine !== turn.current) return;
            found.push(match);
            if (found.length % 10 === 0) setMatches([...found]);
            if (found.length >= MOST) break;
        }
        if (mine !== turn.current) return;
        setMatches([...found]);
        setState('done');
    };

    return (
        <ReaderPanel title="Search this book" onClose={onClose}>
            <form onSubmit={event => void look(event)} className="flex gap-2 px-5 pb-3 pt-1">
                <TextField type="search" aria-label="Words to find" autoFocus value={words} onChange={event => setWords(event.target.value)} className="min-w-0 flex-1" />
                <Button type="submit" variant="primary" size="sm" disabled={!words.trim()}>Search</Button>
            </form>
            <p role="status" className="px-5 pb-2 text-sm text-[var(--vora-text-muted)]">
                {state === 'looking' && 'Searching…'}
                {state === 'done' && (matches.length >= MOST ? `The first ${MOST} matches` : matches.length === 1 ? '1 match' : `${matches.length} matches`)}
            </p>
            <ul className="flex flex-col gap-1 overflow-y-auto px-3 pb-4">
                {matches.map((match, index) => (
                    <li key={index}>
                        <Button type="button" variant="ghost" size="sm" className="w-full flex-col items-start! whitespace-normal text-left font-normal!" onClick={() => onPick(match)}>
                            {match.chapterTitle && <span className="text-xs opacity-75">{match.chapterTitle}</span>}
                            <span>…{match.locator.text?.before}<strong>{match.locator.text?.highlight}</strong>{match.locator.text?.after}…</span>
                        </Button>
                    </li>
                ))}
            </ul>
        </ReaderPanel>
    );
}
