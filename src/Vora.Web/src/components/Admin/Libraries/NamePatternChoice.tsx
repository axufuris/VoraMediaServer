import { useId, type ReactNode } from 'react';
import { TextArea } from '../../Client/Primitives/Field';
import Radio from '../Primitives/Radio';

interface NamePatternChoiceProps {
    label: string;
    automatic: ReactNode;
    custom: ReactNode;
    placeholder: string;
    pattern: string;
    usesPattern: boolean;
    onAutomatic: () => void;
    onCustom: () => void;
    onPatternChange: (pattern: string) => void;
}

export default function NamePatternChoice({ label, automatic, custom, placeholder, pattern, usesPattern, onAutomatic, onCustom, onPatternChange }: NamePatternChoiceProps) {
    const id = useId();
    return (
        <>
            <div className="grid grid-cols-1 gap-3 md:grid-cols-2" role="radiogroup" aria-label={label}>
                <Choice group={id} title="Automatic (recommended)" checked={!usesPattern} onChoose={onAutomatic}>{automatic}</Choice>
                <Choice group={id} title="Custom pattern" checked={usesPattern} onChoose={onCustom}>{custom}</Choice>
            </div>

            {usesPattern && (
                <div className="space-y-1.5">
                    <label htmlFor={`${id}-pattern`} className="block text-xs font-bold uppercase tracking-widest text-[var(--vora-text-muted)]">Pattern</label>
                    <TextArea
                        id={`${id}-pattern`}
                        value={pattern}
                        onChange={e => onPatternChange(e.target.value)}
                        rows={3}
                        spellCheck={false}
                        placeholder={placeholder}
                        className="font-mono text-xs"
                    />
                    <p className="text-xs text-[var(--vora-text-muted)]">A name your pattern doesn't read still goes through the automatic reading, so nothing is lost by trying one.</p>
                </div>
            )}
        </>
    );
}

function Choice({ group, title, checked, onChoose, children }: { group: string; title: string; checked: boolean; onChoose: () => void; children: ReactNode }) {
    return (
        <label className={'flex cursor-pointer gap-3 rounded-md border p-3 ' + (checked ? 'border-[var(--vora-accent-500)] bg-[var(--vora-accent-soft)]' : 'border-[var(--vora-border-subtle)]')}>
            <Radio name={group} checked={checked} onChange={onChoose} className="mt-1" />
            <span>
                <span className="block text-sm font-semibold text-[var(--vora-text-primary)]">{title}</span>
                <span className="mt-0.5 block text-xs text-[var(--vora-text-muted)]">{children}</span>
            </span>
        </label>
    );
}
