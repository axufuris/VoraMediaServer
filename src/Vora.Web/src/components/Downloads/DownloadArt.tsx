import { useState } from 'react';
import { isSound, isVideo, type DownloadType } from '../../offline/downloadInfo';
import { renderNavIcon } from '../../layouts/parts/navIcons';
import { thumbUrl } from '../../utils/thumbnails';

const ART_WIDTH = 160;
const ICONS: Partial<Record<DownloadType, string>> = { Track: 'music', Podcast: 'podcasts', Episode: 'TvShow', Recording: 'dvr' };

export default function DownloadArt({ type, src, dimmed = false }: { type: DownloadType; src: string | null; dimmed?: boolean }) {
    const [failedSrc, setFailedSrc] = useState<string | null>(null);
    const shape = isSound(type) ? 'w-12 aspect-square' : isVideo(type) && type !== 'Movie' ? 'w-20 aspect-video' : 'w-12 aspect-[2/3]';
    return (
        <span className={`flex shrink-0 items-center justify-center overflow-hidden rounded-[var(--vora-radius-sm)] bg-[var(--vora-bg-raised)] text-[var(--vora-text-muted)] ${shape} ${dimmed ? 'opacity-40' : ''}`}>
            {src && src !== failedSrc
                ? <img src={thumbUrl(src, ART_WIDTH)} alt="" className="h-full w-full object-cover" onError={() => setFailedSrc(src)} />
                : renderNavIcon(ICONS[type] ?? type, 'h-5 w-5')}
        </span>
    );
}
