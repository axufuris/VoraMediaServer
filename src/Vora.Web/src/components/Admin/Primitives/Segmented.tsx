import type { ReactNode } from 'react';

interface SegmentedProps<TValue extends string> {
    options: readonly { value: TValue; label: ReactNode }[];
    /** One value, or every value that is on when several can be. */
    value: TValue | readonly TValue[];
    onSelect: (value: TValue) => void;
    label?: string;
    labelledBy?: string;
    className?: string;
}

/** A few choices joined in one box. */
export default function Segmented<TValue extends string>({ options, value, onSelect, label, labelledBy, className }: SegmentedProps<TValue>) {
    const isOneOf = typeof value === 'string';
    return (
        <div role={isOneOf ? 'radiogroup' : 'group'} aria-label={label} aria-labelledby={labelledBy} className={`vora-segmented ${className ?? ''}`.trim()}>
            {options.map(option => {
                const isOn = isOneOf ? option.value === value : value.includes(option.value);
                return (
                    <button
                        key={option.value}
                        type="button"
                        role={isOneOf ? 'radio' : undefined}
                        aria-checked={isOneOf ? isOn : undefined}
                        aria-pressed={isOneOf ? undefined : isOn}
                        data-active={isOn}
                        onClick={() => onSelect(option.value)}
                        className="vora-segment vora-focus-fill"
                    >
                        {option.label}
                    </button>
                );
            })}
        </div>
    );
}
