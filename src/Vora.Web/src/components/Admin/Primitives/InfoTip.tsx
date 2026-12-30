import { useCallback, useEffect, useId, useRef, useState, type FocusEvent, type PointerEvent, type ReactNode } from 'react';
import { createPortal } from 'react-dom';

interface InfoTipProps {
    label: string;
    children: ReactNode;
}

interface Placement {
    host: Element;
    left: number;
    width: number;
    top?: number;
    bottom?: number;
}

type OpenState = 'closed' | 'hover' | 'pinned';

const BOX_WIDTH = 300;
const EDGE = 12;
const GAP = 8;
const ROOM_BELOW = 200;
const LEAVE_DELAY_MS = 150;

function placeBy(button: Element): Placement {
    const host = button.closest('[data-vora-admin]') ?? document.body;
    const anchor = button.getBoundingClientRect();
    const width = Math.min(BOX_WIDTH, window.innerWidth - EDGE * 2);
    const centered = anchor.left + anchor.width / 2 - width / 2;
    const left = Math.max(EDGE, Math.min(centered, window.innerWidth - width - EDGE));
    const roomBelow = window.innerHeight - anchor.bottom;
    return roomBelow < ROOM_BELOW && anchor.top > roomBelow
        ? { host, left, width, bottom: window.innerHeight - anchor.top + GAP }
        : { host, left, width, top: anchor.bottom + GAP };
}

export default function InfoTip({ label, children }: InfoTipProps) {
    const id = useId();
    const buttonRef = useRef<HTMLButtonElement>(null);
    const boxRef = useRef<HTMLDivElement>(null);
    const leaveTimer = useRef<number | undefined>(undefined);
    const [state, setState] = useState<OpenState>('closed');
    const [placement, setPlacement] = useState<Placement | null>(null);
    const isOpen = state !== 'closed' && placement !== null;

    const cancelLeave = useCallback(() => window.clearTimeout(leaveTimer.current), []);

    const close = useCallback(() => {
        cancelLeave();
        setState('closed');
    }, [cancelLeave]);

    const open = (next: OpenState) => {
        cancelLeave();
        if (!buttonRef.current) return;
        setPlacement(placeBy(buttonRef.current));
        setState(next);
    };

    const enter = (e: PointerEvent) => {
        if (e.pointerType === 'touch') return;
        cancelLeave();
        if (state === 'closed') open('hover');
    };

    const leave = (e: PointerEvent) => {
        if (e.pointerType === 'touch' || state !== 'hover') return;
        cancelLeave();
        leaveTimer.current = window.setTimeout(() => setState(current => current === 'hover' ? 'closed' : current), LEAVE_DELAY_MS);
    };

    const focus = (e: FocusEvent<HTMLButtonElement>) => {
        if (e.currentTarget.matches(':focus-visible')) open('hover');
    };

    useEffect(() => cancelLeave, [cancelLeave]);

    useEffect(() => {
        if (!isOpen) return;
        const onKeyDown = (e: KeyboardEvent) => {
            if (e.key !== 'Escape' || e.defaultPrevented) return;
            e.preventDefault();
            close();
        };
        const onPointerDown = (e: globalThis.PointerEvent) => {
            if (!(e.target instanceof Node)) return;
            if (buttonRef.current?.contains(e.target) || boxRef.current?.contains(e.target)) return;
            close();
        };
        const onScroll = (e: Event) => {
            if (e.target instanceof Node && boxRef.current?.contains(e.target)) return;
            close();
        };
        window.addEventListener('keydown', onKeyDown, true);
        window.addEventListener('pointerdown', onPointerDown, true);
        window.addEventListener('scroll', onScroll, true);
        window.addEventListener('resize', close);
        return () => {
            window.removeEventListener('keydown', onKeyDown, true);
            window.removeEventListener('pointerdown', onPointerDown, true);
            window.removeEventListener('scroll', onScroll, true);
            window.removeEventListener('resize', close);
        };
    }, [isOpen, close]);

    return (
        <>
            <button
                ref={buttonRef}
                type="button"
                aria-label={`About ${label}`}
                aria-describedby={isOpen ? id : undefined}
                onPointerEnter={enter}
                onPointerLeave={leave}
                onFocus={focus}
                onBlur={close}
                onClick={() => state === 'pinned' ? close() : open('pinned')}
                className={`relative -my-1 inline-grid h-5 w-5 shrink-0 cursor-pointer place-items-center rounded-full transition-colors before:absolute before:-inset-1.5 before:content-[''] hover:text-[var(--vora-accent-text)] focus-visible:bg-[var(--vora-accent-500)]! focus-visible:text-[var(--vora-accent-contrast)]! focus-visible:outline-none! ${isOpen ? 'text-[var(--vora-accent-text)]' : 'text-[var(--vora-text-muted)]'}`}
            >
                <svg className="h-4 w-4" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" aria-hidden="true">
                    <circle cx="12" cy="12" r="9" />
                    <path d="M12 11v5.5M12 7.5v.01" />
                </svg>
            </button>
            {isOpen && createPortal(
                <div
                    ref={boxRef}
                    id={id}
                    role="tooltip"
                    style={{ left: placement.left, width: placement.width, top: placement.top, bottom: placement.bottom }}
                    onPointerEnter={enter}
                    onPointerLeave={leave}
                    onMouseDown={e => e.preventDefault()}
                    onClick={e => e.stopPropagation()}
                    className="fixed z-[220] max-h-[60vh] overflow-y-auto whitespace-pre-line rounded-[var(--vora-radius-md)] border border-[var(--vora-border-strong)] bg-[var(--vora-bg-raised)] px-3.5 py-3 text-left text-[13px] font-normal normal-case leading-relaxed tracking-normal text-[var(--vora-text-primary)] shadow-[var(--vora-shadow-overlay)]"
                >
                    {children}
                </div>,
                placement.host,
            )}
        </>
    );
}
