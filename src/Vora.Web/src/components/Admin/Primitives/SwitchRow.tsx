import type { ReactNode } from 'react';
import Switch from '../../Client/Primitives/Switch';

interface SwitchRowProps {
    id: string;
    label: string;
    description?: ReactNode;
    checked: boolean;
    onChange: (checked: boolean) => void;
    disabled?: boolean;
    className?: string;
}

export default function SwitchRow({ id, label, description, checked, onChange, disabled, className }: SwitchRowProps) {
    return (
        <div className={`flex items-start justify-between gap-4 ${className ?? ''}`.trim()}>
            <div className="min-w-0">
                <label id={`${id}-label`} htmlFor={id} className="block cursor-pointer text-sm font-semibold text-[var(--vora-text-primary)]">{label}</label>
                {description && <span id={`${id}-help`} className="mt-0.5 block text-xs text-[var(--vora-text-muted)]">{description}</span>}
            </div>
            <Switch
                id={id}
                checked={checked}
                onChange={onChange}
                disabled={disabled}
                aria-labelledby={`${id}-label`}
                aria-describedby={description ? `${id}-help` : undefined}
            />
        </div>
    );
}
