import type { ButtonHTMLAttributes, Ref } from 'react';

export interface SwitchProps extends Omit<ButtonHTMLAttributes<HTMLButtonElement>, 'onChange' | 'children'> {
    checked: boolean;
    onChange: (checked: boolean) => void;
    ref?: Ref<HTMLButtonElement>;
}

export default function Switch({ checked, onChange, className, ...rest }: SwitchProps) {
    return (
        <button
            type="button"
            role="switch"
            aria-checked={checked}
            onClick={() => onChange(!checked)}
            {...rest}
            className={`vora-switch vora-focus-fill ${className ?? ''}`.trim()}
        >
            <span className="vora-switch-thumb" />
        </button>
    );
}
