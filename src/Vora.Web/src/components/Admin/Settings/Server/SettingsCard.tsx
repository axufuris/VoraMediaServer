import type { ReactNode } from 'react';

interface SettingsCardProps {
    title: string;
    description?: ReactNode;
    headingControl?: ReactNode;
    children?: ReactNode;
}

export default function SettingsCard({ title, description, headingControl, children }: SettingsCardProps) {
    return (
        <section className="vora-card p-6 max-md:p-4">
            <div className={children ? 'mb-4' : ''}>
                <h3 className="flex items-center gap-2 text-base font-semibold text-[var(--vora-text-primary)]">
                    {headingControl}
                    {title}
                </h3>
                {description && <p className="mt-1 text-sm text-[var(--vora-text-muted)]">{description}</p>}
            </div>
            {children}
        </section>
    );
}

export function FieldHint({ children }: { children: ReactNode }) {
    return <p className="mt-2 text-xs text-[var(--vora-text-muted)]">{children}</p>;
}
