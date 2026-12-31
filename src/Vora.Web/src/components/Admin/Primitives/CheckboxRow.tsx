import type { ReactNode } from 'react';
import Checkbox from './Checkbox';
import WithInfo from './WithInfo';

interface CheckboxRowProps {
    checked: boolean;
    onChange: (checked: boolean) => void;
    label: string;
    hint?: ReactNode;
    info?: ReactNode;
    disabled?: boolean;
}

export default function CheckboxRow({ checked, onChange, label, hint, info, disabled }: CheckboxRowProps) {
    return (
        <WithInfo label={label} info={info}>
            <label className={`flex items-start gap-3 select-none ${disabled ? 'cursor-not-allowed opacity-50' : 'cursor-pointer'}`}>
                <Checkbox checked={checked} disabled={disabled} onChange={e => onChange(e.target.checked)} className="mt-0.5" />
                <span className="flex flex-col">
                    <span className="text-sm font-medium text-[var(--vora-text-primary)]">{label}</span>
                    {hint && <span className="mt-0.5 text-xs text-[var(--vora-text-muted)]">{hint}</span>}
                </span>
            </label>
        </WithInfo>
    );
}
