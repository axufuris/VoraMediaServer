import type { ButtonHTMLAttributes, Ref } from 'react';
import { iconButtonClass, type IconButtonShape, type IconButtonSurface } from './controlClasses';

export interface IconButtonProps extends ButtonHTMLAttributes<HTMLButtonElement> {
    shape?: IconButtonShape;
    surface?: IconButtonSurface;
    ref?: Ref<HTMLButtonElement>;
}

export default function IconButton({ shape = 'round', surface = 'plain', className, ...rest }: IconButtonProps) {
    return <button {...rest} className={iconButtonClass(shape, surface, className)} />;
}
