import { useEffect, useRef, useState } from 'react';
import type { DictionaryEntry, DictionaryMeaning } from '../../api/Books/dictionaryService';
import { isNotFound } from '../../utils/apiError';
import Button from '../Client/Primitives/Button';
import ReaderPanel from './ReaderPanel';

interface ReaderDictionaryPanelProps {
    word: string;
    lookUp: (word: string) => Promise<DictionaryEntry>;
    onClose: () => void;
}

const SHOWN_AT_FIRST = 3;
const LINK = 'underline underline-offset-2';

export default function ReaderDictionaryPanel({ word, lookUp, onClose }: ReaderDictionaryPanelProps) {
    const bodyRef = useRef<HTMLDivElement>(null);
    const [entry, setEntry] = useState<DictionaryEntry | null>(null);
    const [failure, setFailure] = useState<'missing' | 'away' | null>(null);
    const [attempt, setAttempt] = useState(0);

    useEffect(() => bodyRef.current?.focus({ preventScroll: true }), []);

    useEffect(() => {
        let current = true;
        lookUp(word)
            .then(found => { if (current) setEntry(found); })
            .catch((error: Error) => {
                if (!current) return;
                const missing = isNotFound(error);
                if (!missing) console.error('The dictionary could not be asked', error);
                setFailure(missing ? 'missing' : 'away');
            });
        return () => { current = false; };
    }, [attempt, lookUp, word]);

    return (
        <ReaderPanel title={entry?.word ?? word} onClose={onClose}>
            <div ref={bodyRef} tabIndex={-1} className="flex flex-col gap-4 overflow-y-auto px-5 pb-5 text-sm focus-visible:outline-none!" aria-live="polite">
                {!entry && !failure && <p className="text-[var(--vora-text-muted)]">Looking it up…</p>}
                {failure === 'missing' && <p>The dictionary doesn&apos;t have this word.</p>}
                {failure === 'away' && (
                    <>
                        <p>The dictionary can&apos;t be reached right now.</p>
                        <Button type="button" size="sm" className="self-start" onClick={() => { setFailure(null); setAttempt(count => count + 1); }}>Try again</Button>
                    </>
                )}
                {entry?.meanings.map((meaning, index) => <Meaning key={index} meaning={meaning} word={entry.word} />)}
                {entry && (
                    <p className="text-xs text-[var(--vora-text-muted)]">
                        <a href={entry.creditUrl} target="_blank" rel="noopener noreferrer" className={LINK}>{entry.creditText}</a>
                        {entry.url && <>{' · '}<a href={entry.url} target="_blank" rel="noopener noreferrer" className={LINK}>Whole article</a></>}
                    </p>
                )}
            </div>
        </ReaderPanel>
    );
}

function Meaning({ meaning, word }: { meaning: DictionaryMeaning; word: string }) {
    const [all, setAll] = useState(false);
    const shown = all ? meaning.definitions : meaning.definitions.slice(0, SHOWN_AT_FIRST);
    return (
        <section>
            <h3 className="mb-1 text-xs font-semibold text-[var(--vora-text-secondary)]">
                {[meaning.word === word ? undefined : meaning.word, meaning.partOfSpeech, meaning.language].filter(Boolean).join(' · ')}
            </h3>
            <ol className="m-0 flex list-decimal flex-col gap-1.5 pl-5">
                {shown.map((definition, index) => (
                    <li key={index}>
                        {definition.text}
                        {definition.example && <p className="italic text-[var(--vora-text-muted)]">{definition.example}</p>}
                    </li>
                ))}
            </ol>
            {!all && meaning.definitions.length > SHOWN_AT_FIRST && (
                <Button type="button" variant="ghost" size="xs" className="mt-1" onClick={() => setAll(true)}>Show all {meaning.definitions.length}</Button>
            )}
        </section>
    );
}
