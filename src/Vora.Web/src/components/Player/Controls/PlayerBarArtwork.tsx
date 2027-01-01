import type { ReactNode } from 'react';
import { useIsPhone } from '../../../hooks/useIsPhone';

interface PlayerBarArtworkProps {
    posterUrl?: string;
    fallbackIcon: ReactNode;
    onExpand: () => void;
}

export default function PlayerBarArtwork({ posterUrl, fallbackIcon, onExpand }: PlayerBarArtworkProps) {
    const isPhone = useIsPhone();
    return (
        <button
            type="button"
            className="flex h-16 w-16 shrink-0 cursor-pointer items-center justify-center overflow-hidden rounded-md p-0 transition-all hover:ring-2 max-md:h-12 max-md:w-12"
            onClick={onExpand}
            onMouseDown={isPhone ? undefined : event => event.preventDefault()}
            tabIndex={isPhone ? undefined : -1}
            aria-hidden={isPhone ? undefined : true}
            title="Expand player"
            aria-label="Expand player"
            style={{ background: 'var(--vora-bg-sunken)', border: '1px solid var(--vora-border-subtle)' }}
        >
            {posterUrl ? <img src={posterUrl} alt="" className="max-h-full max-w-full object-contain" /> : fallbackIcon}
        </button>
    );
}
