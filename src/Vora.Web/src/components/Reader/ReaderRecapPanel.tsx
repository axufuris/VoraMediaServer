import { useEffect, useRef } from 'react';
import Button from '../Client/Primitives/Button';
import ReaderPanel from './ReaderPanel';
import type { RecapControls } from './useBookRecap';

interface ReaderRecapPanelProps {
    controls: RecapControls;
    onClose: () => void;
}

const MUTED = 'm-0 text-xs text-[var(--vora-text-muted)]';

export default function ReaderRecapPanel({ controls, onClose }: ReaderRecapPanelProps) {
    const bodyRef = useRef<HTMLDivElement>(null);
    const { recap, failed, refresh, make, turnOn, turnOff } = controls;
    useEffect(() => refresh(), [refresh]);
    useEffect(() => bodyRef.current?.focus({ preventScroll: true }), []);

    return (
        <ReaderPanel title="Recap" onClose={onClose}>
            <div ref={bodyRef} tabIndex={-1} className="flex flex-col gap-4 overflow-y-auto px-5 pb-5 text-sm focus-visible:outline-none!" aria-live="polite">
                {failed && <p role="alert" className="m-0 text-[var(--vora-danger-text)]">That didn&apos;t work. Try again in a moment.</p>}
                {!recap.isOn ? (
                    <>
                        <p className="m-0">A short reminder of what has happened so far and who is who, written by AI from the pages you have read and nothing after them.</p>
                        <p className="m-0">
                            To write it, this server sends the text you have read in a book to {recap.isSentToOpenAi ? 'OpenAI' : 'the AI server it is set up with'} each time you ask for a recap. The book&apos;s title, your name and your notes aren&apos;t sent. It is off until you turn it on, and only for you.
                        </p>
                        <Button type="button" variant="primary" size="sm" className="self-start" onClick={() => void turnOn()}>Turn on and write a recap</Button>
                    </>
                ) : (
                    <Written controls={controls} />
                )}
                {recap.isOn && recap.state !== 'Making' && (
                    <>
                        <div className="flex flex-wrap gap-2">
                            {(recap.state !== 'Ready' || recap.hasReadOn) && (
                                <Button type="button" variant="primary" size="sm" onClick={() => void make()}>{{ None: 'Write a recap', Failed: 'Try again', Ready: 'Bring it up to date', Making: '' }[recap.state]}</Button>
                            )}
                            <Button type="button" variant="ghost" size="sm" onClick={() => void turnOff()}>Turn recaps off</Button>
                        </div>
                        {recap.state === 'Ready' && <p className={MUTED}>Written by AI, so details can be wrong.</p>}
                    </>
                )}
            </div>
        </ReaderPanel>
    );
}

function Written({ controls: { recap } }: { controls: RecapControls }) {
    if (recap.state === 'None') return <p className="m-0">A reminder of what has happened up to the page you are on.</p>;
    if (recap.state === 'Failed') return <p className="m-0">{recap.problem}</p>;
    if (recap.state === 'Making') {
        const percent = Math.round(recap.done * 100);
        return (
            <>
                <p className="m-0">Reading back through the book…</p>
                <div role="progressbar" aria-label="Writing the recap" aria-valuenow={percent} aria-valuemin={0} aria-valuemax={100} className="h-1.5 overflow-hidden rounded-full bg-[var(--vora-bg-canvas)]">
                    <div className="h-full bg-[var(--vora-accent-500)] transition-[width] motion-reduce:transition-none" style={{ width: `${Math.max(percent, 4)}%` }} />
                </div>
                <p className={MUTED}>The first recap of a book takes longest. You can close this and keep reading.</p>
            </>
        );
    }
    return (
        <>
            <p className={MUTED}>{recap.readTo >= 1 ? 'The whole book' : `Up to ${Math.round(recap.readTo * 100)}%`}</p>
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
