import type { Ref } from 'react';
import IconButton from '../../components/Client/Primitives/IconButton';

interface MenuHandleProps {
    isOut: boolean;
    onClick: () => void;
    ref?: Ref<HTMLButtonElement>;
}

/** What shows of a menu that hides itself: a small tab at the left edge of the page. */
export default function MenuHandle({ isOut, onClick, ref }: MenuHandleProps) {
    return (
        <IconButton
            ref={ref}
            shape="square"
            type="button"
            aria-label="Show menu"
            aria-expanded={isOut}
            title="Show menu"
            onClick={onClick}
            className={`absolute left-0 top-1/2 h-16 w-4 -translate-y-1/2 rounded-l-none transition-opacity ${isOut ? 'opacity-0' : ''}`}
            style={{ background: 'var(--vora-bg-raised)', border: '1px solid var(--vora-border-strong)', borderLeft: 0, color: 'var(--vora-text-secondary)' }}
        >
            <svg className="h-4 w-4 shrink-0" fill="none" stroke="currentColor" strokeWidth={2} strokeLinecap="round" strokeLinejoin="round" viewBox="0 0 24 24" aria-hidden="true">
                <polyline points="9 6 15 12 9 18" />
            </svg>
        </IconButton>
    );
}
