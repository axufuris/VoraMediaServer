import type { ReactNode } from 'react';
import Chip from '../Client/Primitives/Chip';
import Switch from '../Client/Primitives/Switch';

export interface Choice<T> {
    value: T;
    label: string;
}

export function Setting({ label, children }: { label: string; children: ReactNode }) {
    return (
        <div role="group" aria-label={label} className="flex flex-col gap-2">
            <span className="text-sm text-[var(--vora-text-secondary)]">{label}</span>
            <div className="flex flex-wrap items-center gap-2">{children}</div>
        </div>
    );
}

export function Choices<T extends string>({ label, options, value, onPick }: { label: string; options: Choice<T>[]; value: T; onPick: (value: T) => void }) {
    return (
        <Setting label={label}>
            {options.map(option => (
                <Chip key={option.value} type="button" size="sm" selected={option.value === value} aria-pressed={option.value === value} onClick={() => onPick(option.value)}>{option.label}</Chip>
            ))}
        </Setting>
    );
}

export function Toggle({ label, hint, checked, onChange }: { label: string; hint?: string; checked: boolean; onChange: (checked: boolean) => void }) {
    return (
        <div className="flex items-center justify-between gap-4 text-sm">
            <span>
                {label}
                {hint && <span className="block text-xs text-[var(--vora-text-muted)]">{hint}</span>}
            </span>
            <Switch aria-label={label} checked={checked} onChange={onChange} />
        </div>
    );
}
