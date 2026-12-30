import type { ReactNode } from 'react';
import InfoTip from './InfoTip';

interface FieldLabelProps {
    htmlFor?: string;
    info?: ReactNode;
    infoLabel?: string;
    children: ReactNode;
}

const LABEL = 'block text-xs font-bold uppercase tracking-widest text-[var(--vora-text-muted)]';

export default function FieldLabel({ htmlFor, info, infoLabel, children }: FieldLabelProps) {
    if (!info) return <label htmlFor={htmlFor} className={`${LABEL} mb-1.5`}>{children}</label>;
    return (
        <div className="mb-1.5 flex items-center gap-1.5">
            <label htmlFor={htmlFor} className={LABEL}>{children}</label>
            <InfoTip label={infoLabel ?? (typeof children === 'string' ? children : 'this field')}>{info}</InfoTip>
        </div>
    );
}
