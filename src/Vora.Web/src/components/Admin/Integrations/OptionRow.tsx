import type { ReactNode } from 'react';

export const ROW_FOCUS_FILL = 'has-[:focus-visible]:border-[var(--vora-accent-500)] has-[:focus-visible]:bg-[var(--vora-accent-500)]';
export const ROW_FOCUS_TEXT = 'group-has-[:focus-visible]:text-[var(--vora-accent-contrast)]!';

interface OptionRowProps {
    id: string;
    type: 'checkbox' | 'radio';
    name?: string;
    checked: boolean;
    onChange: (next: boolean) => void;
    label: string;
    description?: string;
    tag?: ReactNode;
    children?: ReactNode;
}

export default function OptionRow({ id, type, name, checked, onChange, label, description, tag, children }: OptionRowProps) {
    return (
        <label
            htmlFor={id}
            className={`group flex cursor-pointer items-start gap-3 rounded-[var(--vora-radius-md)] border border-[var(--vora-border-subtle)] bg-[var(--vora-bg-sunken)] p-3 ${ROW_FOCUS_FILL}`}
        >
            <input
                id={id}
                type={type}
                name={name}
                checked={checked}
                onChange={e => onChange(e.target.checked)}
                aria-labelledby={`${id}-label`}
                aria-describedby={description ? `${id}-help` : undefined}
                className="mt-0.5 h-4 w-4 shrink-0 cursor-pointer accent-[var(--vora-accent-500)] focus-visible:outline-none"
            />
            <span className="min-w-0 flex-1">
                <span className="flex flex-wrap items-center gap-2">
                    <span id={`${id}-label`} className={`text-sm font-semibold text-[var(--vora-text-primary)] ${ROW_FOCUS_TEXT}`}>{label}</span>
                    {tag}
                </span>
                {description && (
                    <span id={`${id}-help`} className={`mt-0.5 block text-xs text-[var(--vora-text-muted)] ${ROW_FOCUS_TEXT}`}>{description}</span>
                )}
                {children}
            </span>
        </label>
    );
}
