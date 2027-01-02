import type { ReactNode } from 'react';
import { useMenuTrigger } from '../../hooks/useMenuTrigger';
import type { DownloadType } from '../../offline/downloadInfo';
import { MoreIcon } from '../Client/Primitives/ActionIcons';
import IconButton from '../Client/Primitives/IconButton';
import type { MenuEntry, MenuPoint } from '../Client/Primitives/menuEntries';
import MenuItem from '../Client/Primitives/MenuItem';
import DownloadArt from './DownloadArt';
import { downloadSize, type DownloadStatus, type StatusTone } from './downloadLabels';

const toneClass: Record<StatusTone, string> = {
    muted: 'opacity-75',
    danger: 'text-[var(--vora-danger-text)]',
    warning: 'text-[var(--vora-warning-text)]',
    accent: 'text-[var(--vora-accent-text)]',
};

interface DownloadRowProps {
    type: DownloadType;
    title: string;
    line?: string;
    status?: DownloadStatus;
    bytes?: number;
    cover: string | null;
    dimmed?: boolean;
    expanded?: boolean;
    trailing?: ReactNode;
    entries: MenuEntry[];
    onSelect: () => void;
    openMenu: (title: string, entries: MenuEntry[], at: MenuPoint) => void;
}

export default function DownloadRow({ type, title, line, status, bytes, cover, dimmed, expanded, trailing, entries, onSelect, openMenu }: DownloadRowProps) {
    const open = (at: MenuPoint) => openMenu(title, entries, at);
    const trigger = useMenuTrigger(open);
    return (
        <div {...trigger} className="flex items-center gap-2">
            <MenuItem type="button" aria-expanded={expanded} onClick={onSelect} className="min-w-0 flex-1 gap-4 rounded-md">
                <DownloadArt type={type} src={cover} dimmed={dimmed} />
                <span className="flex min-w-0 flex-1 flex-col gap-0.5">
                    <span className="truncate font-medium" title={title}>{title}</span>
                    {line && <span className="truncate text-xs opacity-75">{line}</span>}
                    {status?.text && <span className={`text-xs tabular-nums ${toneClass[status.tone]}`}>{status.text}</span>}
                    {status?.percent !== undefined && (
                        <span role="progressbar" aria-valuenow={status.percent} aria-valuemin={0} aria-valuemax={100} aria-label={`Downloading ${title}`} className="mt-1 block h-1 overflow-hidden rounded-full bg-[var(--vora-border-strong)]">
                            <span className="block h-full bg-[var(--vora-accent-500)]" style={{ width: `${status.percent}%` }} />
                        </span>
                    )}
                </span>
                {bytes !== undefined && <span className="shrink-0 text-xs tabular-nums opacity-75">{downloadSize(bytes)}</span>}
                {trailing}
            </MenuItem>
            <IconButton
                type="button"
                aria-label={`More for ${title}`}
                title="More"
                className="h-9 w-9 shrink-0"
                onClick={event => {
                    const box = event.currentTarget.getBoundingClientRect();
                    open({ x: box.left, y: box.bottom + 6 });
                }}
            >
                <MoreIcon />
            </IconButton>
        </div>
    );
}
