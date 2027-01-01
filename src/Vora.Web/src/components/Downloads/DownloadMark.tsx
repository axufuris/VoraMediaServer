import { cornerLength } from '../Client/Primitives/posterCornerLength';
import { isUnfinished } from './downloadLabels';
import { useDownloads } from './useDownloads';

const RING = 2 * Math.PI * 10;

export default function DownloadMark({ id, aboveBar = false, inRow = false }: { id: string; aboveBar?: boolean; inRow?: boolean }) {
    const { titles } = useDownloads();
    const title = titles.find(({ info }) => info.id === id);
    if (!title) return null;
    const { savedBytes, totalBytes } = title.download;
    const unfinished = isUnfinished(title);
    const part = totalBytes > 0 ? savedBytes / totalBytes : 0;
    const size = inRow ? '1.125rem' : cornerLength(22);
    return (
        <svg role="img" aria-label={unfinished ? 'Downloading' : 'Downloaded'} viewBox="0 0 24 24" className={`block shrink-0 drop-shadow-sm ${aboveBar ? 'mb-2' : ''}`} style={{ width: size, height: size }}>
            <circle cx="12" cy="12" r="12" fill={unfinished ? 'color-mix(in srgb, var(--vora-bg-canvas) 80%, transparent)' : 'var(--vora-accent-500)'} />
            {unfinished && <circle cx="12" cy="12" r="10" fill="none" stroke="var(--vora-accent-500)" strokeWidth="2.5" strokeDasharray={`${RING * part} ${RING}`} transform="rotate(-90 12 12)" />}
            <path d="M12 6.5v9m-3.75-3.5L12 15.75 15.75 12M8 18h8" fill="none" stroke={unfinished ? 'var(--vora-text-primary)' : 'var(--vora-accent-contrast)'} strokeWidth="2" strokeLinecap="round" strokeLinejoin="round" />
        </svg>
    );
}
