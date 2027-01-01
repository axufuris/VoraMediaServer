import { useEffect, useRef, useState, type ReactNode } from 'react';
import { recapService, type BookCharacter, type BookRecap, type WrittenFromBook } from '../../api/Books/recapService';
import Button from '../Client/Primitives/Button';
import { TextField } from '../Client/Primitives/Field';
import { TabStrip } from '../Client/Primitives/Tabs';
import ReaderPanel from './ReaderPanel';
import type { RecapControls } from './useBookRecap';
import { useWrittenFromBook, type WrittenControls } from './useWrittenFromBook';

interface ReaderRecapPanelProps {
    controls: RecapControls;
    onClose: () => void;
}

interface Words {
    none: string;
    turnOn: string;
    make: string;
    bar: string;
}

type Tab = 'recap' | 'characters';

const MUTED = 'm-0 text-xs text-[var(--vora-text-muted)]';
const SEARCH_FROM = 9;
const TABS: { key: Tab; label: string }[] = [{ key: 'recap', label: 'So far' }, { key: 'characters', label: 'Characters' }];

const RECAP_WORDS: Words = {
    none: 'A reminder of what has happened up to the page you are on.',
    turnOn: 'Turn on and write a recap',
    make: 'Write a recap',
    bar: 'Writing the recap',
};

const CHARACTER_WORDS: Words = {
    none: 'Everyone you have met up to the page you are on, who they are and where they first appear.',
    turnOn: 'Turn on and list the characters',
    make: 'List the characters',
    bar: 'Listing the characters',
};

export default function ReaderRecapPanel({ controls, onClose }: ReaderRecapPanelProps) {
    const bodyRef = useRef<HTMLDivElement>(null);
    const [tab, setTab] = useState<Tab>('recap');
    useEffect(() => bodyRef.current?.focus({ preventScroll: true }), []);

    return (
        <ReaderPanel title="Recap" onClose={onClose}>
            <TabStrip tabs={TABS} active={tab} onChange={setTab} size="sm" className="mx-5 mb-3 shrink-0" />
            <div ref={bodyRef} tabIndex={-1} className="flex flex-col gap-4 overflow-y-auto px-5 pb-5 text-sm focus-visible:outline-none!" aria-live="polite">
                {tab === 'recap'
                    ? <WrittenTab controls={controls} words={RECAP_WORDS}>{recap => <Recap recap={recap} />}</WrittenTab>
                    : <CharactersTab bookId={controls.bookId} serverId={controls.serverId} />}
            </div>
        </ReaderPanel>
    );
}

function CharactersTab({ bookId, serverId }: { bookId: string; serverId?: string }) {
    const controls = useWrittenFromBook(recapService.getCharacters, recapService.makeCharacters, bookId, serverId);
    return <WrittenTab controls={controls} words={CHARACTER_WORDS}>{list => <Characters characters={list.characters} />}</WrittenTab>;
}

function WrittenTab<T extends WrittenFromBook>({ controls, words, children }: { controls: WrittenControls<T>; words: Words; children: (written: T) => ReactNode }) {
    const { written, failed, refresh, make, turnOn, turnOff } = controls;
    useEffect(() => refresh(), [refresh]);

    return (
        <>
            {failed && <p role="alert" className="m-0 text-[var(--vora-danger-text)]">That didn&apos;t work. Try again in a moment.</p>}
            {written && !written.isOn && (
                <>
                    <p className="m-0">A short reminder of what has happened so far, and a list of the characters, written by AI from the pages you have read and nothing after them.</p>
                    <p className="m-0">
                        To write them, this server sends the text you have read in a book to {written.isSentToOpenAi ? 'OpenAI' : 'the AI server it is set up with'} when you ask for one. The book&apos;s title, your name and your notes aren&apos;t sent. Both are off until you turn them on, and only for you.
                    </p>
                    <Button type="button" variant="primary" size="sm" className="self-start" onClick={() => void turnOn()}>{words.turnOn}</Button>
                </>
            )}
            {written?.isOn && written.state === 'None' && <p className="m-0">{words.none}</p>}
            {written?.isOn && written.state === 'Failed' && <p className="m-0">{written.problem}</p>}
            {written?.isOn && written.state === 'Making' && <Making done={written.done} label={words.bar} />}
            {written?.isOn && written.state === 'Ready' && (
                <>
                    <p className={MUTED}>{written.readTo >= 1 ? 'The whole book' : `Up to ${Math.round(written.readTo * 100)}%`}</p>
                    {children(written)}
                </>
            )}
            {written?.isOn && written.state !== 'Making' && (
                <>
                    <div className="flex flex-wrap gap-2">
                        {(written.state !== 'Ready' || written.hasReadOn) && (
                            <Button type="button" variant="primary" size="sm" onClick={() => void make()}>{{ None: words.make, Failed: 'Try again', Ready: 'Bring it up to date' }[written.state]}</Button>
                        )}
                        <Button type="button" variant="ghost" size="sm" onClick={() => void turnOff()}>Turn recaps and characters off</Button>
                    </div>
                    {written.state === 'Ready' && <p className={MUTED}>Written by AI, so details can be wrong.</p>}
                </>
            )}
        </>
    );
}

function Making({ done, label }: { done: number; label: string }) {
    const percent = Math.round(done * 100);
    return (
        <>
            <p className="m-0">Reading back through the book…</p>
            <div role="progressbar" aria-label={label} aria-valuenow={percent} aria-valuemin={0} aria-valuemax={100} className="h-1.5 overflow-hidden rounded-full bg-[var(--vora-bg-canvas)]">
                <div className="h-full bg-[var(--vora-accent-500)] transition-[width] motion-reduce:transition-none" style={{ width: `${Math.max(percent, 4)}%` }} />
            </div>
            <p className={MUTED}>The first time takes longest in a book. You can close this and keep reading.</p>
        </>
    );
}

function Recap({ recap }: { recap: BookRecap }) {
    return (
        <>
            {recap.recap.map((paragraph, index) => <p key={index} className="m-0 leading-relaxed">{paragraph}</p>)}
            {recap.people.length > 0 && (
                <section>
                    <h3 className="mb-2 text-sm font-semibold">Who is who</h3>
                    <dl className="m-0 flex flex-col gap-2">
                        {recap.people.map(person => (
                            <div key={person.name}>
                                <dt className="font-medium">{person.name}</dt>
                                <dd className="m-0 text-[var(--vora-text-secondary)]">{person.about}</dd>
                            </div>
                        ))}
                    </dl>
                </section>
            )}
        </>
    );
}

function Characters({ characters }: { characters: BookCharacter[] }) {
    const [words, setWords] = useState('');
    const wanted = words.trim().toLocaleLowerCase();
    const shown = characters.filter(one => [one.name, ...one.alsoCalled].some(name => name.toLocaleLowerCase().includes(wanted)));
    if (characters.length === 0) return <p className="m-0">Nobody has been named in the pages you have read.</p>;
    return (
        <>
            {characters.length >= SEARCH_FROM && <TextField type="search" aria-label="Find a character" placeholder="Find a character" value={words} onChange={event => setWords(event.target.value)} />}
            {shown.length === 0 && <p className="m-0">Nobody by that name so far.</p>}
            <dl className="m-0 flex flex-col gap-3">
                {shown.map(one => (
                    <div key={one.name}>
                        <dt className="font-medium">{one.name}</dt>
                        {one.alsoCalled.length > 0 && <dd className={MUTED}>Also {one.alsoCalled.join(', ')}</dd>}
                        <dd className="m-0 text-[var(--vora-text-secondary)]">{one.about}</dd>
                        {one.firstSeen && <dd className={MUTED}>First seen in {one.firstSeen}</dd>}
                    </div>
                ))}
            </dl>
        </>
    );
}
