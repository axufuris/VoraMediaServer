import type { ReactNode } from 'react';
import Chip from '../../Client/Primitives/Chip';

interface SegmentedProps<TValue extends string> {
    options: readonly { value: TValue; label: ReactNode }[];
    /** One value, or every value that is on when several can be. */
    value: TValue | readonly TValue[];
    onSelect: (value: TValue) => void;
    label?: string;
    labelledBy?: string;
    className?: string;
}

/** A few choices side by side. Each is a chip, so one that is off still looks like something to press. */
export default function Segmented<TValue extends string>({ options, value, onSelect, label, labelledBy, className }: SegmentedProps<TValue>) {
    const isOneOf = typeof value === 'string';
    return (
        <div role={isOneOf ? 'radiogroup' : 'group'} aria-label={label} aria-labelledby={labelledBy} className={`flex flex-wrap gap-2 ${className ?? ''}`.trim()}>
            {options.map(option => {
                const isOn = isOneOf ? option.value === value : value.includes(option.value);
                return (
                    <Chip
                        key={option.value}
                        type="button"
                        role={isOneOf ? 'radio' : undefined}
                        aria-checked={isOneOf ? isOn : undefined}
                        aria-pressed={isOneOf ? undefined : isOn}
                        selected={isOn}
                        onClick={() => onSelect(option.value)}
                    >
                        {option.label}
                    </Chip>
                );
            })}
        </div>
    );
}
