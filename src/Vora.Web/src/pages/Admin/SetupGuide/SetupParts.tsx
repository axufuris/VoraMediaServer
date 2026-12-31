import type { ReactNode } from 'react';
import { Link } from 'react-router-dom';
import { getDesktopBridge } from '../../../desktop/desktopPlayback';
import Checkbox from '../../../components/Admin/Primitives/Checkbox';
export { default as FieldLabel } from '../../../components/Admin/Primitives/FieldLabel';

export function StepHeading({ eyebrow, title, lead }: { eyebrow: string; title: string; lead?: ReactNode }) {
    return (
        <div className="space-y-2">
            <div className="text-[11px] font-bold uppercase tracking-[0.12em] text-[var(--vora-accent-text)]">{eyebrow}</div>
            <h2 className="text-2xl font-semibold tracking-tight text-[var(--vora-text-primary)] [text-wrap:balance]">{title}</h2>
            {lead && <p className="max-w-[64ch] text-[15px] text-[var(--vora-text-secondary)]">{lead}</p>}
        </div>
    );
}

export function WhyNote({ children }: { children: ReactNode }) {
    return (
        <div className="flex max-w-[72ch] gap-3 rounded-[var(--vora-shape-panel)] border border-[var(--vora-border-subtle)] bg-[var(--vora-bg-sunken)] px-4 py-3 text-sm text-[var(--vora-text-secondary)]">
            <svg className="mt-0.5 h-[18px] w-[18px] shrink-0 text-[var(--vora-accent-text)]" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" aria-hidden="true"><circle cx="12" cy="12" r="9" /><path d="M12 11v6M12 7.5v.5" /></svg>
            <div>{children}</div>
        </div>
    );
}

export function SetupCard({ children, highlighted = false }: { children: ReactNode; highlighted?: boolean }) {
    return (
        <section className={`vora-card flex min-w-0 flex-col gap-4 p-5 ${highlighted ? '!border-[color-mix(in_srgb,var(--vora-accent-500)_45%,transparent)]' : ''}`}>
            {children}
        </section>
    );
}

export function CardHeading({ title, subtitle, badges }: { title: string; subtitle?: string; badges?: ReactNode }) {
    return (
        <div className="flex flex-wrap items-start justify-between gap-3">
            <div className="min-w-0">
                <h3 className="text-[15px] font-semibold text-[var(--vora-text-primary)]">{title}</h3>
                {subtitle && <p className="mt-0.5 text-[13px] text-[var(--vora-text-muted)]">{subtitle}</p>}
            </div>
            {badges && <div className="flex flex-wrap items-center gap-1.5">{badges}</div>}
        </div>
    );
}

export function RecommendedBadge({ children = 'Recommended' }: { children?: ReactNode }) {
    return (
        <span className="rounded-full bg-[var(--vora-accent-soft)] px-2 py-0.5 text-[10.5px] font-bold uppercase tracking-wider text-[var(--vora-accent-text)]">
            {children}
        </span>
    );
}

export function Hint({ children }: { children: ReactNode }) {
    return <p className="mt-1.5 max-w-[72ch] text-xs text-[var(--vora-text-muted)]">{children}</p>;
}

export const textLinkClass = 'font-semibold text-[var(--vora-accent-text)] hover:underline';

export function KeepPlaceLink({ to, className = textLinkClass, children }: { to: string; className?: string; children: ReactNode }) {
    return getDesktopBridge() !== null
        ? <Link to={to} className={className}>{children}</Link>
        : <a href={to} target="_blank" rel="noreferrer" className={className}>{children}</a>;
}

export function CheckRow({ id, checked, onChange, label, hint }: { id: string; checked: boolean; onChange: (next: boolean) => void; label: string; hint?: ReactNode }) {
    return (
        <label htmlFor={id} className="flex cursor-pointer items-start gap-2.5">
            <Checkbox id={id} checked={checked} onChange={e => onChange(e.target.checked)} className="mt-[3px]" />
            <span className="min-w-0 text-sm text-[var(--vora-text-secondary)]">
                {label}
                {hint && <span className="block text-xs text-[var(--vora-text-muted)]">{hint}</span>}
            </span>
        </label>
    );
}

export function StatusMessage({ tone, children }: { tone: 'ok' | 'error' | 'info'; children: ReactNode }) {
    const color = tone === 'ok' ? 'text-[var(--vora-success-text)]' : tone === 'error' ? 'text-[var(--vora-danger-text)]' : 'text-[var(--vora-info-text)]';
    return <p role={tone === 'error' ? 'alert' : 'status'} className={`flex items-start gap-1.5 text-[13px] ${color}`}>{children}</p>;
}
