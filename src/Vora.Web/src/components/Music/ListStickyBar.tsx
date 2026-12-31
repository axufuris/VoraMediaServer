import type { ReactNode } from 'react';

interface ListStickyBarProps {
    visible: boolean;
    title: string;
    children: ReactNode;
}

export default function ListStickyBar({ visible, title, children }: ListStickyBarProps) {
    return (
        <div className="sticky top-[var(--vora-bar-room,0px)] z-20 h-0">
            {visible && (
                <div
                    data-music-list-bar=""
                    className="vora-float flex items-center gap-3 rounded-xl px-3 py-2"
                >
                    {children}
                    <span className="min-w-0 truncate text-sm font-semibold text-[var(--vora-text-primary)]">{title}</span>
                </div>
            )}
        </div>
    );
}
