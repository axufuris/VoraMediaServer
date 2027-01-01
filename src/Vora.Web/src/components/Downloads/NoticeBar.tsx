import type { ReactNode } from 'react';

export default function NoticeBar({ children, action, className = '' }: { children: ReactNode; action?: ReactNode; className?: string }) {
    return (
        <section role="status" className={`flex flex-wrap items-center justify-between gap-4 rounded-[var(--vora-radius-lg)] border border-[color-mix(in_srgb,var(--vora-info-500)_45%,transparent)] bg-[var(--vora-info-soft)] px-5 py-4 text-sm text-[var(--vora-text-primary)] ${className}`}>
            <p className="m-0 min-w-0 flex-1 basis-64">{children}</p>
            {action}
        </section>
    );
}
