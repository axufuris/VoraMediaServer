import type { ButtonHTMLAttributes, Ref } from 'react';

export type MenuItemTone = 'default' | 'muted' | 'accent' | 'danger';

export interface MenuItemProps extends ButtonHTMLAttributes<HTMLButtonElement> {
    tone?: MenuItemTone;
    ref?: Ref<HTMLButtonElement>;
}

export default function MenuItem({ tone = 'default', className, ...rest }: MenuItemProps) {
    return <button {...rest} data-tone={tone === 'default' ? undefined : tone} className={`vora-menu-item vora-row-interactive ${className ?? ''}`.trim()} />;
}
