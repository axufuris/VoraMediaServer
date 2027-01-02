import type { ComponentType, ReactNode } from 'react';
import type { Season } from '../../../api/Media/mediaService';
import { MoreIcon } from '../../Client/Primitives/ActionIcons';
import Chip from '../../Client/Primitives/Chip';
import IconButton from '../../Client/Primitives/IconButton';
import MediaCard from '../../Client/Primitives/MediaCard';
import MediaGrid from '../../Client/Primitives/MediaGrid';
import { CornerChip } from '../../Client/Primitives/WatchedBadge';
import MediaRow, { MediaRowItem } from '../../Client/Primitives/MediaRow';
import PersonCard from '../../Client/Primitives/PersonCard';
import VideoCard from '../../Client/Primitives/VideoCard';
import { PREVIEW_EPISODES, PREVIEW_TITLES } from './previewArt';
import { CAST, EXTRAS, LIBRARY_TITLES, nothing, SAMPLE_PICTURES, SHOW, type PreviewTitle } from './previewSamples';

/** A row in an app: it runs to the edge of the screen and has no arrows. */
export function AppRow({ title, children }: { title: string; children: ReactNode }) {
    return <MediaRow title={title} hasArrows={false} className="pr-0!">{children}</MediaRow>;
}

interface RowCardProps {
    title: PreviewTitle & { progress?: number };
    selected?: boolean;
    onClick?: () => void;
}

export function RowCard({ title, selected, onClick = nothing }: RowCardProps) {
    const isEpisode = title.progress !== undefined && title.title === SHOW.title;
    return (
        <MediaRowItem>
            <MediaCard
                title={title.title}
                captionLines={isEpisode ? [PREVIEW_EPISODES[1].title, 'S1 · E2'] : [title.year]}
                badge={isEpisode ? <CornerChip label="E2" /> : undefined}
                imageUrl={title.imageUrl}
                uncachedImage
                progressPercent={title.progress}
                selected={selected}
                onClick={onClick}
            />
        </MediaRowItem>
    );
}

export function SeasonCard({ season, onPick }: { season: Season; onPick: () => void }) {
    return (
        <MediaRowItem>
            <MediaCard title={season.title} captionLines={['5 episodes']} imageUrl={PREVIEW_TITLES[season.seasonNumber + 2].imageUrl} uncachedImage onClick={onPick} />
        </MediaRowItem>
    );
}

/** Cast & Crew and Extras, in the row the device draws them in. */
export function CastAndExtras({ Row }: { Row: ComponentType<{ title: string; children: ReactNode }> }) {
    return (
        <>
            <Row title="Cast & Crew">
                {CAST.map(({ id, ...person }) => <MediaRowItem key={id}><PersonCard {...person} size="sm" onClick={nothing} /></MediaRowItem>)}
            </Row>
            <Row title="Extras">
                {EXTRAS.map(extra => <MediaRowItem key={extra.title}><VideoCard {...extra} onClick={nothing} /></MediaRowItem>)}
            </Row>
        </>
    );
}

export function LibraryGrid() {
    return (
        <MediaGrid>
            {LIBRARY_TITLES.map(({ title, year, imageUrl }) => <MediaCard key={title} title={title} captionLines={[year]} imageUrl={imageUrl} uncachedImage fill onClick={nothing} />)}
        </MediaGrid>
    );
}

export function LibraryTools() {
    return (
        <div className="flex flex-wrap items-center gap-2">
            <Chip size="lg">All</Chip>
            <Chip size="lg">Date Added</Chip>
            <Chip size="lg" aria-label="Descending">↓</Chip>
            <span className="ml-1 text-sm" style={{ color: 'var(--vora-text-muted)' }}>{LIBRARY_TITLES.length} items</span>
        </div>
    );
}

export function LibraryActions({ className = 'h-10 w-10' }: { className?: string }) {
    return <IconButton shape="square" surface="raised" aria-label="Library actions" className={className}><MoreIcon /></IconButton>;
}

const STRIP_EDGE = 'linear-gradient(to bottom, var(--vora-bg-canvas) 80%, transparent)';

/** The name of a library over a strip of its artwork, as the TV, tablet and phone apps show it. */
export function LibraryStrip({ className }: { className: string }) {
    return (
        <header className={`relative flex items-end ${className}`}>
            <div className="absolute inset-0 flex" style={{ background: 'var(--vora-bg-canvas)', maskImage: STRIP_EDGE, WebkitMaskImage: STRIP_EDGE }}>
                {SAMPLE_PICTURES.map(url => <img key={url} src={url} alt="" className="h-full min-w-0 flex-1 object-cover opacity-55" />)}
                <div className="absolute inset-0" style={{ background: 'linear-gradient(to bottom, transparent, var(--vora-bg-canvas) 96%)' }} />
            </div>
            <div className="relative flex items-center gap-3">
                <h1 className="m-0 text-3xl font-semibold">Movies</h1>
                <LibraryActions className="h-9 w-9" />
                <span className="flex items-center gap-1.5 rounded-full px-2.5 py-1 text-[11px]" style={{ background: 'color-mix(in srgb, var(--vora-text-primary) 6%, transparent)', color: 'var(--vora-text-secondary)' }}>
                    <span className="h-1.5 w-1.5 rounded-full" style={{ background: 'var(--vora-accent-500)' }} />
                    Library · Movies
                </span>
                <span className="text-xs" style={{ color: 'var(--vora-text-secondary)' }}>{LIBRARY_TITLES.length} items</span>
            </div>
        </header>
    );
}
