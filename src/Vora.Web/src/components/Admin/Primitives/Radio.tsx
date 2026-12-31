import type { InputHTMLAttributes } from 'react';

export default function Radio({ className, ...rest }: Omit<InputHTMLAttributes<HTMLInputElement>, 'type'>) {
    return <input type="radio" {...rest} className={`vora-checkbox rounded-full ${className ?? ''}`.trim()} />;
}
