import { useEffect, useRef, useState } from 'react';
import { errorDetail } from '../../utils/apiError';
import Button from '../Client/Primitives/Button';
import { SelectField } from '../Client/Primitives/Field';
import ReaderPanel from './ReaderPanel';
import { keepLanguage, languageToStartWith, type TranslationControls } from './useBookTranslation';

interface ReaderTranslatePanelProps {
    text: string;
    bookLanguage?: string;
    controls: TranslationControls;
    onClose: () => void;
}

const MUTED = 'm-0 text-xs text-[var(--vora-text-muted)]';

export default function ReaderTranslatePanel({ text, bookLanguage, controls, onClose }: ReaderTranslatePanelProps) {
    const { options, translate } = controls;
    const bodyRef = useRef<HTMLDivElement>(null);
    const [to, setTo] = useState(() => languageToStartWith(options, bookLanguage));
    const [translation, setTranslation] = useState<string | null>(null);
    const [failure, setFailure] = useState<string | null>(null);
    const [attempt, setAttempt] = useState(0);

    useEffect(() => bodyRef.current?.focus({ preventScroll: true }), []);

    useEffect(() => {
        let current = true;
        translate(text, to)
            .then(found => { if (current) setTranslation(found); })
            .catch((error: Error) => {
                if (!current) return;
                console.error('The selected words could not be translated', error);
                setFailure(errorDetail(error, "Couldn't translate this"));
            });
        return () => { current = false; };
    }, [attempt, text, to, translate]);

    const startOver = () => {
        setTranslation(null);
        setFailure(null);
    };
    const pick = (code: string) => {
        startOver();
        setTo(code);
        keepLanguage(code);
    };

    return (
        <ReaderPanel title="Translate" onClose={onClose}>
            <div ref={bodyRef} tabIndex={-1} className="flex flex-col gap-4 overflow-y-auto px-5 pb-5 text-sm focus-visible:outline-none!">
                <p lang={bookLanguage} className="m-0 line-clamp-4 whitespace-pre-line text-[var(--vora-text-secondary)]">{text}</p>
                <SelectField aria-label="Translate into" value={to} onChange={event => pick(event.target.value)}>
                    {options.languages.map(language => <option key={language.code} value={language.code}>{language.name}</option>)}
                </SelectField>
                <div aria-live="polite" className="flex flex-col gap-3">
                    {translation === null && !failure && <p className="m-0 text-[var(--vora-text-muted)]">Translating…</p>}
                    {failure && (
                        <>
                            <p className="m-0">{failure}</p>
                            <Button type="button" size="sm" className="self-start" onClick={() => { startOver(); setAttempt(count => count + 1); }}>Try again</Button>
                        </>
                    )}
                    {translation !== null && <p lang={to} dir="auto" className="m-0 whitespace-pre-line text-base leading-relaxed">{translation}</p>}
                </div>
                <p className={MUTED}>Translated by AI, so it can be wrong. Only the words you selected are sent to {options.isSentToOpenAi ? 'OpenAI' : 'the AI server this server is set up with'}.</p>
            </div>
        </ReaderPanel>
    );
}
