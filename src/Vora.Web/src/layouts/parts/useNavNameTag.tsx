import { useState, type ReactNode } from 'react';
import { createPortal } from 'react-dom';
import { isKeyboardFocus } from '../../utils/keyboardFocus';

const GAP = 12;

/** How far a menu on its way out still is from its place. Its layout box ignores the slide. */
function leftToSlide(menu: HTMLElement): number {
    const place = menu.offsetParent;
    return place ? place.getBoundingClientRect().left + place.clientLeft + menu.offsetLeft - menu.getBoundingClientRect().left : 0;
}

/** The name of the entry under the mouse or the keyboard, beside a menu that only shows icons. Entries carry it in `data-nav-name`. */
export function useNavNameTag(isEnabled: boolean): { handlers: React.HTMLAttributes<HTMLElement>; tag: ReactNode } {
    const [shown, setShown] = useState<{ name: string; left: number; top: number } | null>(null);
    if (!isEnabled) return { handlers: {}, tag: null };

    const hide = () => setShown(null);
    const show = (target: EventTarget, menu: HTMLElement) => {
        const entry = (target as Element).closest<HTMLElement>('[data-nav-name]');
        if (!entry) return hide();
        const box = entry.getBoundingClientRect();
        setShown({ name: entry.dataset.navName ?? '', left: box.right + leftToSlide(menu) + GAP, top: box.top + box.height / 2 });
    };
    return {
        handlers: {
            onPointerOver: e => { if (e.pointerType !== 'touch') show(e.target, e.currentTarget); },
            onPointerLeave: hide,
            onFocus: e => { if (isKeyboardFocus(e.target)) show(e.target, e.currentTarget); },
            onBlur: hide,
            onClick: hide,
            onScrollCapture: hide,
        },
        tag: shown && createPortal(
            <div
                data-vora-portal=""
                aria-hidden="true"
                className="pointer-events-none fixed z-[101] -translate-y-1/2 whitespace-nowrap rounded-md px-3 py-1.5 text-sm font-medium max-md:hidden"
                style={{
                    left: shown.left,
                    top: shown.top,
                    background: 'var(--vora-bg-raised)',
                    color: 'var(--vora-text-primary)',
                    border: '1px solid var(--vora-border-strong)',
                    boxShadow: 'var(--vora-shadow-md)',
                }}
            >
                {shown.name}
            </div>,
            document.body,
        ),
    };
}
