export type ButtonVariant = 'primary' | 'secondary' | 'ghost' | 'danger' | 'danger-soft' | 'link';
export type ButtonSize = 'xs' | 'sm' | 'md' | 'lg';
export type ChipSize = 'sm' | 'md' | 'lg' | 'icon' | 'tile';
export type IconButtonShape = 'round' | 'square';
export type IconButtonSurface = 'plain' | 'raised' | 'glass' | 'accent' | 'danger';

function join(...parts: (string | undefined)[]): string {
    return parts.filter(Boolean).join(' ');
}

export function buttonClass(variant: ButtonVariant = 'secondary', size: ButtonSize = 'md', className?: string): string {
    return join('vora-button', `vora-button-${variant}`, `vora-button-${size}`, 'vora-focus-fill', className);
}

export function chipClass(size: ChipSize = 'md', className?: string): string {
    return join('vora-chip', `vora-chip-${size}`, 'vora-pill', 'vora-focus-fill', className);
}

export function iconButtonClass(shape: IconButtonShape = 'round', surface: IconButtonSurface = 'plain', className?: string): string {
    return join('vora-icon-button', `vora-icon-button-${shape}`, `vora-icon-button-${surface}`, 'vora-focus-fill', className);
}

export type FieldSize = 'sm' | 'md';

export function fieldClass(size: FieldSize = 'md', className?: string): string {
    return join('vora-field', size === 'sm' ? 'vora-field-sm' : undefined, className);
}
