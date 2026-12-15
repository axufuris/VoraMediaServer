import type { ReactNode } from 'react';

export const LIST_BAR_BUTTON = 'vora-button-primary flex cursor-pointer items-center gap-1.5 rounded px-3 py-1 text-xs font-bold';

interface ListStickyBarProps {
    visible: boolean;
    title: string;
    children: ReactNode;
}

export default function ListStickyBar({ visible, title, children }: ListStickyBarProps) {
    return (
        <div className="sticky top-0 z-20 h-0">
            {visible && (
                <div
                    data-music-list-bar=""
                    className="flex items-center gap-3 border-b border-[var(--vora-border-subtle)] bg-[var(--vora-bg-canvas)] py-2 shadow-[var(--vora-shadow-md)]"
                >
                    {children}
                    <span className="min-w-0 truncate text-sm font-semibold text-[var(--vora-text-primary)]">{title}</span>
                </div>
            )}
        </div>
    );
}
