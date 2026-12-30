import type { ReactNode } from 'react';
import InfoTip from './InfoTip';

interface WithInfoProps {
    label: string;
    info?: ReactNode;
    children: ReactNode;
}

export default function WithInfo({ label, info, children }: WithInfoProps) {
    if (!info) return <>{children}</>;
    return (
        <div className="flex items-center gap-1.5">
            {children}
            <InfoTip label={label}>{info}</InfoTip>
        </div>
    );
}
