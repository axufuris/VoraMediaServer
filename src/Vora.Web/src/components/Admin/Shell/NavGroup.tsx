import { useId, type ReactNode } from 'react';

interface NavGroupProps {
    title: string;
    open: boolean;
    onToggle?: () => void;
    badge?: ReactNode;
    children: ReactNode;
}

export default function NavGroup({ title, open, onToggle, badge, children }: NavGroupProps) {
    const panelId = useId();
    return (
        <div>
            <h3 className="m-0">
                <button
                    type="button"
                    aria-expanded={open}
                    aria-controls={panelId}
                    onClick={onToggle}
                    className="vora-row-interactive vora-focus-fill flex w-full cursor-pointer items-center gap-2 rounded-[var(--vora-shape-button)] px-3 py-2 text-left text-[11px] font-bold uppercase tracking-widest text-[var(--vora-text-muted)]"
                >
                    <span className="flex-1 truncate">{title}</span>
                    {!open && badge}
                    <svg className={`h-3.5 w-3.5 shrink-0 transition-transform ${open ? 'rotate-90' : ''}`} fill="none" stroke="currentColor" viewBox="0 0 24 24" aria-hidden="true"><path strokeLinecap="round" strokeLinejoin="round" strokeWidth={2} d="M9 5l7 7-7 7" /></svg>
                </button>
            </h3>
            <div id={panelId} hidden={!open} className="mt-0.5 space-y-0.5">{children}</div>
        </div>
    );
}
