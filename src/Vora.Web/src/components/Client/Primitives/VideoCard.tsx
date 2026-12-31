import { useState } from 'react';
import YouTubeMark from './YouTubeMark';

export interface VideoCardProps {
    title: string;
    imageUrl?: string | null;
    label?: string | null;
    // A second line under the name, quieter: where the video comes from.
    caption?: string | null;
    // The video plays from YouTube: its mark goes in the top-right corner.
    youTube?: boolean;
    onClick: () => void;
}

// The single 16:9 tile for trailers, teasers and local extras — used by the
// media details Extras row and the discovery details Trailers row.
export default function VideoCard({ title, imageUrl, label, caption, youTube = false, onClick }: VideoCardProps) {
    const [failedUrl, setFailedUrl] = useState<string | null>(null);
    const showImage = !!imageUrl && failedUrl !== imageUrl;

    return (
        <button
            type="button"
            onClick={onClick}
            className="group flex cursor-pointer flex-col text-left"
            style={{ width: 'calc(var(--vora-video-w) * var(--vora-extras-scale))', background: 'transparent', border: 'none', padding: 0 }}
        >
            <div
                className="relative w-full overflow-hidden border border-[var(--vora-border-subtle)] transition-colors group-hover:border-[var(--vora-accent-500)]"
                style={{
                    aspectRatio: '16 / 9',
                    borderRadius: 'var(--vora-shape-card)',
                    boxShadow: 'var(--vora-shadow-md)',
                    background: 'var(--vora-bg-sunken)',
                }}
            >
                {showImage ? (
                    <img
                        src={imageUrl!}
                        alt={title}
                        loading="lazy"
                        decoding="async"
                        onError={() => setFailedUrl(imageUrl ?? null)}
                        className="h-full w-full object-cover transition-transform duration-300 group-hover:scale-[1.03]"
                    />
                ) : (
                    <div className="flex h-full w-full items-center justify-center" style={{ color: 'var(--vora-text-disabled)' }}>
                        <svg width="40" height="40" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth={1.5}>
                            <path strokeLinecap="round" strokeLinejoin="round" d="M7 4v16M17 4v16M3 8h4m10 0h4M3 12h18M3 16h4m10 0h4M4 20h16a1 1 0 001-1V5a1 1 0 00-1-1H4a1 1 0 00-1 1v14a1 1 0 001 1z" />
                        </svg>
                    </div>
                )}
                <div className="absolute inset-0 flex items-center justify-center">
                    <div
                        className="flex h-[calc(3.5rem*min(1,var(--vora-extras-scale)))] w-[calc(3.5rem*min(1,var(--vora-extras-scale)))] items-center justify-center rounded-full pl-1 backdrop-blur-sm transition-all group-hover:scale-110"
                        style={{
                            background: 'color-mix(in srgb, var(--vora-text-primary) 92%, transparent)',
                            color: 'var(--vora-text-inverse)',
                            border: '1px solid color-mix(in srgb, var(--vora-text-primary) 90%, transparent)',
                            boxShadow: 'var(--vora-shadow-md)',
                        }}
                    >
                        <svg width="24" height="24" viewBox="0 0 20 20" fill="currentColor"><path d="M4 4l12 6-12 6z" /></svg>
                    </div>
                </div>
                {label && (
                    <div
                        className="absolute left-2 top-2 rounded px-2 py-1 font-bold uppercase tracking-wider backdrop-blur-md"
                        style={{
                            background: 'color-mix(in srgb, var(--vora-bg-canvas) 78%, transparent)',
                            color: 'var(--vora-text-primary)',
                            border: '1px solid var(--vora-border-strong)',
                            fontSize: 'var(--vora-card-badge-size)',
                            letterSpacing: '0.06em',
                        }}
                    >
                        {label}
                    </div>
                )}
                {youTube && <YouTubeMark className="absolute right-2 top-2.5 h-5 w-auto" />}
            </div>
            <div
                className="mt-2.5 line-clamp-2 font-semibold transition-colors group-hover:text-[var(--vora-accent-text)]"
                style={{ color: 'var(--vora-text-primary)', fontSize: 'var(--vora-card-title-size)' }}
            >
                {title}
            </div>
            {caption && (
                <div className="mt-0.5 truncate" style={{ color: 'var(--vora-text-muted)', fontSize: 'var(--vora-card-caption-size)' }}>
                    {caption}
                </div>
            )}
        </button>
    );
}
