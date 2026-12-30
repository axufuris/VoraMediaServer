import type { ButtonHTMLAttributes, Ref } from 'react';
import { chipClass, type ChipSize } from './controlClasses';

export interface ChipProps extends ButtonHTMLAttributes<HTMLButtonElement> {
    selected?: boolean;
    size?: ChipSize;
    ref?: Ref<HTMLButtonElement>;
}

export default function Chip({ selected = false, size = 'md', className, ...rest }: ChipProps) {
    return <button {...rest} data-active={selected} className={chipClass(size, className)} />;
}
