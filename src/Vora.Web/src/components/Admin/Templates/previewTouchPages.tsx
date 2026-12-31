import { useState, type ReactNode } from 'react';
import type { TemplateDevice } from '../../../theme/types';
import { BookmarkIcon, CheckIcon, MoreIcon, PlayIcon, RestartIcon, StarIcon } from '../../Client/Primitives/ActionIcons';
import Button from '../../Client/Primitives/Button';
import CinematicBackdrop from '../../Client/Primitives/CinematicBackdrop';
import { HeroChip, HeroIconButton } from '../../Client/Primitives/DetailHero';
import HolidayBanner from '../../Client/Primitives/HolidayBanner';
import IconButton from '../../Client/Primitives/IconButton';
import MediaCard from '../../Client/Primitives/MediaCard';
import { TabStrip } from '../../Client/Primitives/Tabs';
import SeasonPills from '../../Media/SeasonPills';
import { PREVIEW_EPISODES } from './previewArt';
import { AppRow, CastAndExtras, LibraryGrid, LibraryStrip, LibraryTools, RowCard, SeasonCard } from './previewParts';
import { CONTINUE_WATCHING, GENRES, HOME_TABS, LIBRARY_TABS, MOVIE, MOVIE_OVERVIEW, OTHER_MOVIES, SEASONS, SHOW, SHOW_OVERVIEW, nothing } from './previewSamples';

// Over a template's picture the apps also fade the artwork's top and right edges.
const HERO_TOP_EDGE = 'linear-gradient(to bottom, transparent, var(--vora-bg-canvas) 20%)';
const HERO_RIGHT_EDGE = 'linear-gradient(to right, var(--vora-bg-canvas) 85%, transparent)';

function TabletHero({ hasPicture }: { hasPicture: boolean }) {
    const topEdge = hasPicture ? HERO_TOP_EDGE : undefined;
    const rightEdge = hasPicture ? HERO_RIGHT_EDGE : undefined;
    return (
        <section aria-label="Featured" className="relative flex h-[300px] items-center">
            <div data-testid="tablet-hero-art" className="pointer-events-none absolute inset-y-0 right-0 w-[62%]" style={{ maskImage: topEdge, WebkitMaskImage: topEdge }}>
                <div className="h-full" style={{ maskImage: rightEdge, WebkitMaskImage: rightEdge }}><CinematicBackdrop src={SHOW.backdropUrl} mask="edge" fill /></div>
            </div>
            <div className="relative w-1/2 pl-6">
                <p className="m-0 text-xs font-semibold uppercase" style={{ color: 'var(--vora-accent-text)' }}>Continue Watching</p>
                <h2 className="m-0 mt-2 text-[34px] font-bold leading-tight">{SHOW.title}</h2>
                <p className="m-0 mt-2.5 text-base" style={{ color: 'var(--vora-text-secondary)' }}>S1 · E2 · 48m · TV-14</p>
                <p className="m-0 mt-1.5 text-base" style={{ color: 'var(--vora-text-muted)' }}>{GENRES}</p>
                <p className="m-0 mt-2.5 line-clamp-2 text-base" style={{ color: 'var(--vora-text-secondary)' }}>{SHOW_OVERVIEW}</p>
                <Button variant="primary" className="mt-3.5"><PlayIcon size={14} />Resume</Button>
            </div>
        </section>
    );
}

export function TouchHomePage({ device, hasPicture }: { device: TemplateDevice; hasPicture: boolean }) {
    const [tab, setTab] = useState('home');
    const isTablet = device === 'tablet';
    return (
        <div className="pb-8">
            {!isTablet && <div className="px-4 py-2"><HolidayBanner /></div>}
            <div className="flex items-center gap-4 px-4 py-1">
                <TabStrip className="flex-1" active={tab} onChange={setTab} tabs={HOME_TABS} />
                {isTablet && <HolidayBanner className="max-w-[280px]" />}
            </div>
            <div className="flex items-start justify-between gap-3 px-4 py-4 md:px-6">
                <div>
                    <h1 className="m-0 text-[32px] font-semibold leading-tight" style={{ color: 'var(--vora-accent-500)' }}>Home</h1>
                    <p className="m-0 text-[13px]" style={{ color: 'var(--vora-text-muted)' }}>My server</p>
                </div>
                <Button size="sm">Customize</Button>
            </div>
            {isTablet && <TabletHero hasPicture={hasPicture} />}
            <div className="space-y-5">
                <AppRow title="Continue Watching">{CONTINUE_WATCHING.map(title => <RowCard key={title.title} title={title} />)}</AppRow>
                <AppRow title="Recently Added Movies">{OTHER_MOVIES.map(title => <RowCard key={title.title} title={title} />)}</AppRow>
            </div>
        </div>
    );
}

export function TouchLibraryPage() {
    const [tab, setTab] = useState('library');
    return (
        <div className="pb-8">
            <LibraryStrip className="h-[124px] px-4 md:px-6" />
            <div className="space-y-4 px-4 pt-3 md:px-6">
                <TabStrip active={tab} onChange={setTab} tabs={LIBRARY_TABS} />
                <LibraryTools />
                <div className="md:[--vora-card-w-md:140px]"><LibraryGrid /></div>
            </div>
        </div>
    );
}

interface TouchDetailProps {
    backdropUrl: string;
    pills?: ReactNode;
    title: string;
    facts: string;
    rating: string;
    hasFileFacts?: boolean;
    playLabel: string;
    overview: string;
    children: ReactNode;
}

const GROUND_EDGE = 'linear-gradient(to bottom, var(--vora-bg-canvas) 86%, transparent)';
const PICTURE_EDGE = 'linear-gradient(to bottom, var(--vora-bg-canvas) 35%, transparent)';

const column = 'relative mx-auto max-w-[640px] px-4';

function TouchDetail({ backdropUrl, pills, title, facts, rating, hasFileFacts = false, playLabel, overview, children }: TouchDetailProps) {
    return (
        <div data-vora-title-page="" className="relative pb-8">
            <div data-testid="touch-backdrop" className="relative aspect-video max-h-[420px] w-full" style={{ background: 'var(--vora-bg-canvas)', maskImage: GROUND_EDGE, WebkitMaskImage: GROUND_EDGE }}>
                <img src={backdropUrl} alt="" className="h-full w-full object-cover" style={{ maskImage: PICTURE_EDGE, WebkitMaskImage: PICTURE_EDGE }} />
            </div>
            <IconButton surface="glass" aria-label="Back" className="absolute left-3 top-3 h-10 w-10">
                <svg width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2.5" aria-hidden="true"><polyline points="15 18 9 12 15 6" /></svg>
            </IconButton>
            <div className={`${column} -mt-[54px]`}>
                {pills}
                <h1 className="m-0 mt-2 text-center text-[28px] font-bold leading-tight">{title}</h1>
                <div className="mt-2 flex flex-wrap items-center justify-center gap-2 text-[13px]" style={{ color: 'var(--vora-text-secondary)' }}>
                    {facts}
                    <HeroChip>{rating}</HeroChip>
                </div>
                {hasFileFacts && <div className="mt-2 flex justify-center gap-2"><HeroChip tone="accent">4K</HeroChip><HeroChip>English 5.1</HeroChip></div>}
                <Button variant="primary" size="lg" className="mt-4 w-full"><PlayIcon size={14} />{playLabel}</Button>
                <div className="mt-3 flex gap-3">
                    <HeroIconButton label="Start over" onClick={nothing}><RestartIcon /></HeroIconButton>
                    <HeroIconButton label="Add to watchlist" onClick={nothing}><BookmarkIcon /></HeroIconButton>
                    <HeroIconButton label="Rate" onClick={nothing}><StarIcon /></HeroIconButton>
                    <HeroIconButton label="Watched" active onClick={nothing}><CheckIcon bold /></HeroIconButton>
                    <HeroIconButton label="More actions" onClick={nothing}><MoreIcon /></HeroIconButton>
                </div>
                <h2 className="m-0 mt-5 text-base font-semibold">Overview</h2>
                <p className="m-0 mt-2 text-sm" style={{ color: 'var(--vora-text-secondary)' }}>{overview}</p>
            </div>
            <div className="mt-6 space-y-5">{children}</div>
        </div>
    );
}

export function TouchTitlePage() {
    return (
        <TouchDetail backdropUrl={MOVIE.backdropUrl} title={MOVIE.title} facts={`${MOVIE.year} · 1h 52m · ${GENRES}`} rating="PG-13" hasFileFacts playLabel="Play" overview={MOVIE_OVERVIEW}>
            <CastAndExtras Row={AppRow} />
            <AppRow title="More like this">{OTHER_MOVIES.map(title => <RowCard key={title.title} title={title} />)}</AppRow>
        </TouchDetail>
    );
}

export function TouchSeasonPage() {
    const [seasonId, setSeasonId] = useState<string | undefined>(SEASONS[0].id);
    const season = SEASONS.find(({ id }) => id === seasonId);
    return (
        <TouchDetail
            backdropUrl={SHOW.backdropUrl}
            pills={<SeasonPills seasons={SEASONS} currentId={seasonId} onPick={({ id }) => setSeasonId(id)} showTitle={SHOW.title} showIsCurrent={!season} onPickShow={() => setSeasonId(undefined)} />}
            title={SHOW.title}
            facts={season ? GENRES : `${SHOW.year} · ${GENRES}`}
            rating="TV-14"
            playLabel="Resume S1 E2"
            overview={SHOW_OVERVIEW}
        >
            {season ? (
                <section className={column}>
                    <h2 className="m-0 mb-3 text-base font-semibold">Episodes</h2>
                    <ol className="m-0 list-none space-y-4 p-0">
                        {PREVIEW_EPISODES.map((episode, index) => (
                            <li key={episode.title} className="flex items-center gap-3">
                                <div className="w-[124px] shrink-0">
                                    <MediaCard title={episode.title} hideCaption imageUrl={episode.imageUrl} uncachedImage shape="still" fill isPlayed={index === 0} progressPercent={index === 1 ? 40 : undefined} onClick={nothing} />
                                </div>
                                <div className="min-w-0">
                                    <p className="m-0 text-[11px]" style={{ color: 'var(--vora-text-muted)' }}>E{index + 1} · 48m</p>
                                    <p className="m-0 text-sm font-semibold">{episode.title}</p>
                                    <p className="m-0 mt-0.5 line-clamp-3 text-xs" style={{ color: 'var(--vora-text-secondary)' }}>{episode.overview}</p>
                                </div>
                            </li>
                        ))}
                    </ol>
                </section>
            ) : (
                <AppRow title="Seasons">{SEASONS.map(item => <SeasonCard key={item.id} season={item} onPick={() => setSeasonId(item.id)} />)}</AppRow>
            )}
        </TouchDetail>
    );
}
