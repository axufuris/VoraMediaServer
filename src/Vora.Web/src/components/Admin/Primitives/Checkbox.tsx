import type { InputHTMLAttributes, Ref } from 'react';

export interface CheckboxProps extends Omit<InputHTMLAttributes<HTMLInputElement>, 'type'> {
    ref?: Ref<HTMLInputElement>;
}

export default function Checkbox({ className, ...rest }: CheckboxProps) {
    return <input type="checkbox" {...rest} className={`vora-checkbox ${className ?? ''}`.trim()} />;
}
