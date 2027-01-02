import type { ReactNode } from 'react';
import type { MediaLibrary } from '../../api/Media/libraryService';
import { LIBRARY_TYPE_LABELS } from '../../utils/libraryTypes';
import { thumbUrl } from '../../utils/thumbnails';

// The header hides a template's picture, and gives way to it at its bottom edge.
const HERO_EDGE = 'linear-gradient(to bottom, var(--vora-bg-canvas) 80%, transparent 100%)';

interface LibraryHeroProps {
    library: Pick<MediaLibrary, 'name' | 'type'>;
    totalItems: number;
    totalCollections: number;
    samplePosters: string[];
    itemName?: string;
    itemsName?: string;
    actions?: ReactNode;
}

export default function LibraryHero({ library, totalItems, totalCollections, samplePosters, itemName = 'item', itemsName = `${itemName}s`, actions }: LibraryHeroProps) {
    return (
        <header className="relative" style={{ minHeight: 280 }}>
            {/* Backdrop and gradient layers are wrapped in their own overflow-hidden box so
                the actions dropdown can escape the header bounds without being clipped. */}
            <div
                className="vora-behind-bar absolute inset-x-0 bottom-0 overflow-hidden bg-[var(--vora-bg-canvas)]"
                style={{ WebkitMaskImage: HERO_EDGE, maskImage: HERO_EDGE }}
            >
                <div className="absolute inset-0 flex">
                    {samplePosters.length === 0 && <div className="flex-1" style={{ background: 'var(--vora-bg-sunken)' }} />}
                    {samplePosters.slice(0, 6).map((url, i) => (
                        <div
                            key={`${url}-${i}`}
                            className="flex-1"
                            style={{
                                backgroundImage: `url("${thumbUrl(url, 780, 'backdrop')}")`,
                                backgroundSize: 'cover',
                                backgroundPosition: 'center',
                                opacity: 0.55,
                            }}
                        />
                    ))}
                </div>
                <div
                    className="absolute inset-0"
                    style={{
                        backgroundImage: 'linear-gradient(180deg, color-mix(in srgb, var(--vora-bg-canvas) 25%, transparent) 0%, transparent 35%, var(--vora-bg-canvas) 96%), linear-gradient(90deg, color-mix(in srgb, var(--vora-bg-canvas) 55%, transparent) 0%, transparent 70%)',
                    }}
                />
            </div>
            <div className="relative px-8 max-md:px-4 pt-16 pb-14">
                <div className="inline-flex items-center gap-2 rounded-full px-3 py-1 text-xs font-medium" style={{ background: 'color-mix(in srgb, var(--vora-text-primary) 6%, transparent)', border: '1px solid var(--vora-border-subtle)', color: 'var(--vora-text-secondary)' }}>
                    <span style={{ width: 6, height: 6, borderRadius: '50%', background: 'var(--vora-accent-500)' }} />
                    Library · {LIBRARY_TYPE_LABELS[library.type] ?? library.type}
                </div>
                <div className="mt-3 flex items-center gap-4">
                    <h1 className="m-0 text-5xl font-semibold" style={{ color: 'var(--vora-text-primary)', letterSpacing: '-0.02em' }}>{library.name}</h1>
                    {actions}
                </div>
                <div className="mt-3 flex flex-wrap gap-x-4 gap-y-1 text-sm" style={{ color: 'var(--vora-text-secondary)' }}>
                    <span>{totalItems.toLocaleString()} {totalItems === 1 ? itemName : itemsName}</span>
                    {totalCollections > 0 && <span>·</span>}
                    {totalCollections > 0 && <span>{totalCollections} {totalCollections === 1 ? 'collection' : 'collections'}</span>}
                </div>
            </div>
        </header>
    );
}
