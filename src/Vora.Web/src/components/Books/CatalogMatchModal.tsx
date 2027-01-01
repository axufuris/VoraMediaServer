import { useEffect, useState, type FormEvent, type ReactNode } from 'react';
import { errorDetail } from '../../utils/apiError';
import { secureImageUrl } from '../../utils/secureImageUrl';
import ArtImage from '../Client/Primitives/ArtImage';
import Button from '../Client/Primitives/Button';
import { TextField } from '../Client/Primitives/Field';
import { Modal } from '../Common/Modal';

export interface CatalogMatchOption {
    key: string;
    title: string;
    lines: string[];
    coverUrl?: string | null;
}

export interface CatalogMatches<T extends CatalogMatchOption> {
    options: T[];
    unavailable: string[];
}

interface CatalogMatchModalProps<T extends CatalogMatchOption> {
    intro: ReactNode;
    first: { label: string; value: string };
    second: { label: string; value: string; numeric?: boolean };
    squareCovers?: boolean;
    search: (first: string, second: string) => Promise<CatalogMatches<T>>;
    apply: (option: T) => Promise<void>;
    onClose: () => void;
}

interface Answer<T extends CatalogMatchOption> extends CatalogMatches<T> {
    attempt: number;
    error: string | null;
}

export default function CatalogMatchModal<T extends CatalogMatchOption>({ intro, first, second, squareCovers, search, apply, onClose }: CatalogMatchModalProps<T>) {
    const [firstText, setFirstText] = useState(first.value);
    const [secondText, setSecondText] = useState(second.value);
    const [request, setRequest] = useState({ first: first.value, second: second.value, attempt: 0 });
    const [answer, setAnswer] = useState<Answer<T> | null>(null);
    const [pickedKey, setPickedKey] = useState<string | null>(null);
    const [applying, setApplying] = useState(false);
    const [failure, setFailure] = useState<string | null>(null);

    const current = answer?.attempt === request.attempt ? answer : null;
    const picked = current?.options.find(option => option.key === pickedKey);

    useEffect(() => {
        let wanted = true;
        search(request.first, request.second)
            .then(found => { if (wanted) setAnswer({ ...found, attempt: request.attempt, error: null }); })
            .catch(error => { if (wanted) setAnswer({ options: [], unavailable: [], attempt: request.attempt, error: errorDetail(error, 'Search failed') }); });
        return () => { wanted = false; };
    }, [request, search]);

    const submit = (event: FormEvent) => {
        event.preventDefault();
        setPickedKey(null);
        setFailure(null);
        setRequest(previous => ({ first: firstText.trim(), second: secondText.trim(), attempt: previous.attempt + 1 }));
    };

    const use = async () => {
        if (!picked) return;
        setApplying(true);
        setFailure(null);
        try {
            await apply(picked);
            onClose();
        } catch (error) {
            setFailure(errorDetail(error, 'Could not apply the match'));
            setApplying(false);
        }
    };

    return (
        <Modal isOpen onClose={applying ? () => { } : onClose} size="2xl" surface="gray-900" cardClassName="flex max-h-[85vh] flex-col overflow-hidden">
            <div className="flex min-h-0 flex-1 flex-col">
                <div className="shrink-0 border-b p-6 max-md:p-4" style={{ borderColor: 'var(--vora-border-subtle)', background: 'var(--vora-bg-canvas)' }}>
                    <h2 className="m-0 text-2xl font-bold" style={{ color: 'var(--vora-text-primary)' }}>Fix match</h2>
                    <p className="m-0 mt-1 text-sm" style={{ color: 'var(--vora-text-muted)' }}>{intro}</p>
                    <form onSubmit={submit} className="mt-4 flex flex-col gap-2 sm:flex-row">
                        <TextField type="search" value={firstText} onChange={event => setFirstText(event.target.value)} placeholder={first.label} aria-label={first.label} className="min-w-0 flex-1" />
                        <TextField
                            type={second.numeric ? 'number' : 'search'}
                            inputMode={second.numeric ? 'numeric' : undefined}
                            value={secondText}
                            onChange={event => setSecondText(event.target.value)}
                            placeholder={second.label}
                            aria-label={second.label}
                            className={second.numeric ? 'w-full sm:w-28' : 'min-w-0 flex-1'}
                        />
                        <Button variant="secondary" size="sm" type="submit">Search</Button>
                    </form>
                </div>

                <div className="min-h-0 flex-1 overflow-y-auto p-4" aria-busy={current === null}>
                    {current === null ? (
                        <p className="py-12 text-center text-sm" style={{ color: 'var(--vora-text-muted)' }}>Searching…</p>
                    ) : current.error ? (
                        <p className="py-12 text-center text-sm" role="alert" style={{ color: 'var(--vora-danger-text)' }}>{current.error}</p>
                    ) : (
                        <>
                            {current.unavailable.length > 0 && (
                                <p className="m-0 mb-3 text-sm" role="status" style={{ color: 'var(--vora-text-secondary)' }}>
                                    {`${current.unavailable.join(' and ')} can't be asked right now. Try again later to see more.`}
                                </p>
                            )}
                            {current.options.length === 0 ? (
                                <p className="py-12 text-center text-sm" style={{ color: 'var(--vora-text-muted)' }}>No matches found. Try other words.</p>
                            ) : (
                                <ul className="m-0 list-none space-y-2 p-0" aria-label="Matches">
                                    {current.options.map(option => (
                                        <li key={option.key}>
                                            <label
                                                className="vora-row-interactive flex w-full cursor-pointer items-start gap-4 rounded-lg border p-3 has-[:focus-visible]:bg-[var(--vora-accent-soft)]"
                                                style={{
                                                    background: option.key === pickedKey ? 'var(--vora-accent-soft)' : undefined,
                                                    borderColor: option.key === pickedKey ? 'var(--vora-accent-soft-hover)' : 'var(--vora-border-subtle)',
                                                }}
                                            >
                                                <input type="radio" name="catalog-match" className="sr-only" checked={option.key === pickedKey} onChange={() => setPickedKey(option.key)} />
                                                <span className={`w-16 shrink-0 overflow-hidden rounded ${squareCovers ? 'aspect-square' : 'aspect-[2/3]'}`}>
                                                    <ArtImage src={secureImageUrl(option.coverUrl, 'poster')} alt="" />
                                                </span>
                                                <span className="min-w-0 flex-1">
                                                    <span className="block font-semibold" style={{ color: option.key === pickedKey ? 'var(--vora-accent-text)' : 'var(--vora-text-primary)' }}>{option.title}</span>
                                                    {option.lines.map(line => <span key={line} className="mt-0.5 block text-sm" style={{ color: 'var(--vora-text-secondary)' }}>{line}</span>)}
                                                </span>
                                            </label>
                                        </li>
                                    ))}
                                </ul>
                            )}
                        </>
                    )}
                </div>

                <div className="flex shrink-0 flex-col gap-3 border-t p-5 sm:flex-row sm:items-center sm:justify-between" style={{ borderColor: 'var(--vora-border-subtle)', background: 'var(--vora-bg-canvas)' }}>
                    <p className="m-0 text-sm" role={failure ? 'alert' : undefined} style={{ color: failure ? 'var(--vora-danger-text)' : 'var(--vora-text-muted)' }}>
                        {failure ?? (picked ? `Match to ${picked.title}` : 'Select a match to apply.')}
                    </p>
                    <div className="flex gap-3">
                        <Button variant="secondary" type="button" onClick={onClose} disabled={applying}>Cancel</Button>
                        <Button variant="primary" type="button" onClick={() => { void use(); }} disabled={!picked || applying}>{applying ? 'Applying…' : 'Apply match'}</Button>
                    </div>
                </div>
            </div>
        </Modal>
    );
}
