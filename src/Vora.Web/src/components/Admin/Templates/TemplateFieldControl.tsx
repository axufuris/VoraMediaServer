import { useId, useState, type ReactNode } from 'react';
import { formatColor, parseColor, toHex } from '../../../theme/templateColors';
import { isToken, readSetting } from '../../../theme/templateDraft';
import type { PartialThemeManifest, ThemeManifest } from '../../../theme/types';
import WithInfo from '../Primitives/WithInfo';
import type { ChoiceField, ColorField, FlagField, NumberField, TemplateField, TextField } from './templateFields';

interface ControlProps<TField> {
    field: TField;
    draft: PartialThemeManifest;
    saved: PartialThemeManifest;
    complete: ThemeManifest;
    /** `undefined` undoes a color or size, and makes an optional setting automatic again. */
    onChange: (value: unknown) => void;
}

type WayBack = 'Undo' | 'Reset';

/** The last one that is on: a later setting wins over those before it. */
const chosenFlag = (field: FlagField, manifest: object) =>
    field.options.filter(({ name }) => readSetting(manifest, `${field.path}.${name}`) === true).at(-1)?.name;

/** Every template has a value for each token, so those go back to the saved one. The rest can be left out. */
function wayBack({ field, draft, saved }: ControlProps<TemplateField>): WayBack | null {
    if (field.kind === 'flag') return chosenFlag(field, draft) ? 'Reset' : null;
    const own = readSetting(draft, field.path);
    if (isToken(field.path)) return own === readSetting(saved, field.path) ? null : 'Undo';
    return own === undefined ? null : 'Reset';
}

function FieldRow({ id, label, hint, info, back, onBack, children }: { id: string; label: string; hint?: string; info?: string; back: WayBack | null; onBack: () => void; children: ReactNode }) {
    return (
        <div className="flex flex-wrap items-center justify-between gap-x-4 gap-y-2 py-2.5">
            <div className="min-w-0 flex-1 basis-28">
                <WithInfo label={label} info={info}>
                    <label htmlFor={id} className="text-sm font-medium" style={{ color: 'var(--vora-text-primary)' }}>{label}</label>
                </WithInfo>
                {hint && <p className="m-0 text-xs" style={{ color: 'var(--vora-text-muted)' }}>{hint}</p>}
            </div>
            <div className="flex items-center gap-2">
                {children}
                <button
                    type="button"
                    onClick={onBack}
                    aria-label={`${back ?? 'Reset'} ${label}`}
                    title={back === 'Undo' ? 'Go back to the last saved value' : 'Go back to normal'}
                    className="cursor-pointer rounded px-1.5 py-1 text-xs font-medium"
                    style={{ color: 'var(--vora-text-muted)', visibility: back ? undefined : 'hidden' }}
                >
                    {back ?? 'Reset'}
                </button>
            </div>
        </div>
    );
}

export function ColorInput({ id, label, value, onChange }: { id: string; label: string; value: string; onChange: (value: string) => void }) {
    const [typed, setTyped] = useState<string | null>(null);
    const parsed = parseColor(value) ?? { r: 0, g: 0, b: 0, a: 1 };
    const commitTyped = () => {
        const next = parseColor(typed ?? undefined);
        // A plain #rrggbb keeps the opacity beside it.
        if (next) onChange(formatColor(next.a < 1 ? next : { ...next, a: parsed.a }));
        setTyped(null);
    };

    return (
        <>
            <input
                type="color"
                aria-label={`${label}: pick a color`}
                value={toHex(parsed)}
                onChange={e => onChange(formatColor({ ...parseColor(e.target.value)!, a: parsed.a }))}
                className="h-8 w-10 shrink-0 cursor-pointer rounded border bg-transparent p-0.5"
                style={{ borderColor: 'var(--vora-border-strong)' }}
            />
            <input
                id={id}
                type="text"
                spellCheck={false}
                value={typed ?? toHex(parsed)}
                onChange={e => setTyped(e.target.value)}
                onBlur={commitTyped}
                onKeyDown={e => { if (e.key === 'Enter') commitTyped(); }}
                className="vora-input font-mono text-xs"
                style={{ width: '6rem' }}
            />
            <label className="flex items-center gap-1 text-xs" style={{ color: 'var(--vora-text-muted)' }} title="Opacity: 100 is solid, 0 is invisible">
                <input
                    type="number"
                    min={0}
                    max={100}
                    aria-label={`${label}: opacity, in percent`}
                    value={Math.round(parsed.a * 100)}
                    onChange={e => onChange(formatColor({ ...parsed, a: Math.min(100, Math.max(0, Number(e.target.value))) / 100 }))}
                    className="vora-input"
                    style={{ width: '4rem' }}
                />
                % opacity
            </label>
        </>
    );
}

function ColorControl(props: ControlProps<ColorField>) {
    const { field, complete, onChange } = props;
    const id = useId();
    const value = readSetting(complete, field.path) as string | undefined;
    return (
        <FieldRow id={id} label={field.label} hint={field.hint} info={field.info} back={wayBack(props)} onBack={() => onChange(undefined)}>
            {value !== undefined
                ? <ColorInput id={id} label={field.label} value={value} onChange={onChange} />
                : (
                    <>
                        <span className="text-xs" style={{ color: 'var(--vora-text-muted)' }}>Automatic</span>
                        <button
                            id={id}
                            type="button"
                            aria-label={`Choose a color for ${field.label}`}
                            onClick={() => onChange(field.automatic ? complete.tokens.colors[field.automatic] : undefined)}
                            className="vora-button-secondary text-xs"
                        >
                            Choose
                        </button>
                    </>
                )}
        </FieldRow>
    );
}

function NumberControl(props: ControlProps<NumberField>) {
    const { field, complete, onChange } = props;
    const id = useId();
    const current = readSetting(complete, field.path);
    const value = current === undefined ? '' : parseFloat(String(current));
    const [typed, setTyped] = useState<string | null>(null);

    const commit = () => {
        if (typed !== null && typed !== '') {
            const kept = Math.min(field.max, Math.max(field.min, Math.round(Number(typed))));
            onChange(field.asText ? `${kept}px` : kept);
        }
        setTyped(null);
    };

    return (
        <FieldRow id={id} label={field.label} hint={field.hint} info={field.info} back={wayBack(props)} onBack={() => onChange(undefined)}>
            <span className="text-xs" style={{ color: 'var(--vora-text-muted)' }}>{field.min} to {field.max}</span>
            <input
                id={id}
                type="number"
                min={field.min}
                max={field.max}
                placeholder="Auto"
                value={typed ?? value}
                onChange={e => {
                    const next = Number(e.target.value);
                    // The arrows and complete numbers show at once; half-typed ones wait.
                    if (e.target.value !== '' && next >= field.min && next <= field.max) {
                        setTyped(null);
                        onChange(field.asText ? `${Math.round(next)}px` : Math.round(next));
                    } else {
                        setTyped(e.target.value);
                    }
                }}
                onBlur={commit}
                className="vora-input"
                style={{ width: '5rem' }}
            />
        </FieldRow>
    );
}

function ChoiceControl(props: ControlProps<ChoiceField>) {
    const { field, complete, onChange } = props;
    const id = useId();
    const index = field.options.findIndex(option => option.value === readSetting(complete, field.path));
    return (
        <FieldRow id={id} label={field.label} hint={field.hint} info={field.info} back={wayBack(props)} onBack={() => onChange(undefined)}>
            <select
                id={id}
                value={index < 0 ? '' : String(index)}
                onChange={e => onChange(e.target.value === '' ? undefined : field.options[Number(e.target.value)].value)}
                className="vora-input cursor-pointer"
                style={{ width: '16rem', maxWidth: '100%' }}
            >
                <option value="">Normal ({field.automatic.toLowerCase()})</option>
                {field.options.map((option, i) => <option key={option.label} value={i}>{option.label}</option>)}
            </select>
        </FieldRow>
    );
}

function FlagControl(props: ControlProps<FlagField>) {
    const { field, complete, onChange } = props;
    const id = useId();
    return (
        <FieldRow id={id} label={field.label} hint={field.hint} info={field.info} back={wayBack(props)} onBack={() => onChange(undefined)}>
            <select
                id={id}
                value={chosenFlag(field, complete) ?? ''}
                onChange={e => onChange(e.target.value || undefined)}
                className="vora-input cursor-pointer"
                style={{ width: '16rem', maxWidth: '100%' }}
            >
                <option value="">Normal ({field.automatic.toLowerCase()})</option>
                {field.options.map(({ name, label }) => <option key={name} value={name}>{label}</option>)}
            </select>
        </FieldRow>
    );
}

function TextControl(props: ControlProps<TextField>) {
    const { field, draft, onChange } = props;
    const id = useId();
    return (
        <FieldRow id={id} label={field.label} hint={field.hint} info={field.info} back={wayBack(props)} onBack={() => onChange(undefined)}>
            <input
                id={id}
                type="text"
                maxLength={field.maxLength}
                placeholder={field.placeholder}
                value={String(readSetting(draft, field.path) ?? '')}
                onChange={e => onChange(e.target.value || undefined)}
                className="vora-input"
                style={{ width: '13rem' }}
            />
        </FieldRow>
    );
}

export default function TemplateFieldControl(props: ControlProps<TemplateField>) {
    const { field, ...rest } = props;
    if (field.shownWhen && !field.shownWhen(props.complete)) return null;
    switch (field.kind) {
        case 'color': return <ColorControl field={field} {...rest} />;
        case 'number': return <NumberControl field={field} {...rest} />;
        case 'choice': return <ChoiceControl field={field} {...rest} />;
        case 'flag': return <FlagControl field={field} {...rest} />;
        case 'text': return <TextControl field={field} {...rest} />;
    }
}
