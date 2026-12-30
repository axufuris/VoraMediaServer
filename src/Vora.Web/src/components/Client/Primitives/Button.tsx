import type { ButtonHTMLAttributes, Ref } from 'react';
import { buttonClass, type ButtonSize, type ButtonVariant } from './controlClasses';

export interface ButtonProps extends ButtonHTMLAttributes<HTMLButtonElement> {
    variant?: ButtonVariant;
    size?: ButtonSize;
    ref?: Ref<HTMLButtonElement>;
}

export default function Button({ variant = 'secondary', size = 'md', className, ...rest }: ButtonProps) {
    const filled = variant === 'danger';
    return (
        <button
            data-filled={filled ? 'true' : undefined}
            data-tone={filled ? 'danger' : undefined}
            {...rest}
            className={buttonClass(variant, size, className)}
        />
    );
}
