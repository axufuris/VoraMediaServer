import { useState, type ReactNode } from 'react';
import { BookmarkIcon, CheckIcon, MoreIcon, PlayIcon, RestartIcon, StarIcon } from '../../Client/Primitives/ActionIcons';
import Button from '../../Client/Primitives/Button';
import CinematicBackdrop from '../../Client/Primitives/CinematicBackdrop';
import { HeroChip, HeroIconButton } from '../../Client/Primitives/DetailHero';
import HolidayBanner from '../../Client/Primitives/HolidayBanner';
import MediaCard from '../../Client/Primitives/MediaCard';
import { MediaRowItem } from '../../Client/Primitives/MediaRow';
import { TabStrip } from '../../Client/Primitives/Tabs';
import { CornerChip } from '../../Client/Primitives/WatchedBadge';
import SeasonPills from '../../Media/SeasonPills';
import { PREVIEW_EPISODES } from './previewArt';
import { AppRow, CastAndExtras, LibraryGrid, LibraryStrip, LibraryTools, RowCard, SeasonCard } from './previewParts';
import { CONTINUE_WATCHING, GENRES, HOME_TABS, LIBRARY_TABS, MOVIE, MOVIE_OVERVIEW, OTHER_MOVIES, SEASONS, SHOW, SHOW_OVERVIEW, nothing } from './previewSamples';

// Every size here is the TV app's own, on its page of 960 by 540. Its tabs and
// buttons are a little smaller than the web's, which is what the zoom is for.

function Clock() {
    return <span className="shrink-0 rounded-full px-2.5 py-1 text-[13px]" style={{ background: 'color-mix(in srgb, var(--vora-bg-canvas) 70%, transparent)' }}>8:30 PM</span>;
}

function TvBackdrop({ url }: { url: string }) {
    return (
        <div data-testid="tv-backdrop" className="pointer-events-none absolute right-0 top-0 aspect-video w-[500px]">
            <CinematicBackdrop src={url} mask="edge" fill />
        </div>
    );
}

export function TvHomePage() {
    const [tab, setTab] = useState('home');
    const [focused, setFocused] = useState<{ row: string; title: string }>({ row: 'continue', title: SHOW.title });
    const isResuming = focused.row === 'continue';
    const title = [SHOW, ...OTHER_MOVIES].find(item => item.title === focused.title) ?? SHOW;
    const isShow = title === SHOW;
    const facts = isShow && isResuming ? 'S1 · E2   ·   48m   ·   TV-14' : `${title.year}   ·   1h 52m   ·   PG-13`;
    const card = (row: string) => (item: typeof SHOW) => (
        <RowCard key={item.title} title={item} selected={focused.row === row && focused.title === item.title} onClick={() => setFocused({ row, title: item.title })} />
    );
    return (
        <div className="relative pb-6">
            <TvBackdrop url={title.backdropUrl} />
            <div className="relative flex items-center gap-3 pl-10 pr-5 pt-2 [zoom:0.9]">
                <TabStrip className="flex-1" wraps={false} active={tab} onChange={setTab} tabs={HOME_TABS} />
                <HolidayBanner className="max-w-[280px]" />
                <Button size="sm">Customize</Button>
                <Clock />
            </div>
            <section aria-label="Featured" className="relative h-[200px] w-[520px] pl-14 pt-2">
                <p className="m-0 text-xs font-semibold" style={{ color: 'var(--vora-accent-text)' }}>{isResuming ? 'Continue Watching' : 'Movie'}</p>
                <h1 className="m-0 mt-2 text-[28px] font-bold leading-tight">{title.title}</h1>
                <p className="m-0 mt-2.5 whitespace-pre text-sm" style={{ color: 'var(--vora-text-secondary)' }}>{facts}</p>
                <p className="m-0 mt-1.5 text-[13px]" style={{ color: 'var(--vora-text-muted)' }}>{GENRES}</p>
                <p className="m-0 mt-3 line-clamp-2 text-sm" style={{ color: 'var(--vora-text-secondary)' }}>{isShow ? SHOW_OVERVIEW : MOVIE_OVERVIEW}</p>
            </section>
            <div className="relative space-y-2 [&_h2]:-mb-1.5">
                <AppRow title="Continue Watching">{CONTINUE_WATCHING.map(card('continue'))}</AppRow>
                <AppRow title="Recently Added Movies">{OTHER_MOVIES.map(card('added'))}</AppRow>
            </div>
        </div>
    );
}

export function TvLibraryPage() {
    const [tab, setTab] = useState('library');
    return (
        <div className="relative pb-6">
            <LibraryStrip className="h-12 pl-9" />
            <div className="absolute right-5 top-2"><Clock /></div>
            <div className="space-y-4 pl-7 pr-9 pt-3">
                <TabStrip active={tab} onChange={setTab} tabs={LIBRARY_TABS} />
                <div className="pl-4"><LibraryTools /></div>
                <LibraryGrid />
            </div>
        </div>
    );
}

interface TvDetailProps {
    backdropUrl: string;
    pills?: ReactNode;
    title: string;
    subtitle?: string;
    facts: string;
    rating: string;
    playLabel?: string;
    overview: string;
    children: ReactNode;
}

function TvDetail({ backdropUrl, pills, title, subtitle, facts, rating, playLabel, overview, children }: TvDetailProps) {
    return (
        <div data-vora-title-page="" className="relative pb-6">
            <TvBackdrop url={backdropUrl} />
            <div className="absolute right-5 top-2"><Clock /></div>
            <div className="relative min-h-[290px] pl-14 pr-11 pt-3">
                <div className="h-11 w-[600px] [zoom:0.85]">{pills}</div>
                <h1 className="m-0 text-[22px] font-bold leading-tight">{title}</h1>
                {subtitle && <p className="m-0 mt-0.5 text-sm" style={{ color: 'var(--vora-text-secondary)' }}>{subtitle}</p>}
                <div className="mt-2.5 flex items-center gap-2 text-[13px]" style={{ color: 'var(--vora-text-secondary)' }}>
                    {facts}
                    <HeroChip>{rating}</HeroChip>
                </div>
                <div className="mt-3 flex items-center gap-2 [zoom:0.9] [&>.vora-icon-button-square]:h-8 [&>.vora-icon-button-square]:w-8">
                    {playLabel
                        ? <Button variant="primary" size="sm"><PlayIcon size={12} />{playLabel}</Button>
                        : <HeroIconButton label="Play" onClick={nothing}><PlayIcon size={12} /></HeroIconButton>}
                    <HeroIconButton label="Start over" onClick={nothing}><RestartIcon size={16} /></HeroIconButton>
                    <HeroIconButton label="Add to watchlist" onClick={nothing}><BookmarkIcon size={16} /></HeroIconButton>
                    <HeroIconButton label="Rate" onClick={nothing}><StarIcon size={16} /></HeroIconButton>
                    <HeroIconButton label="Watched" active onClick={nothing}><CheckIcon size={16} bold /></HeroIconButton>
                    <HeroIconButton label="More actions" onClick={nothing}><MoreIcon size={16} /></HeroIconButton>
                </div>
                <p className="m-0 mt-3 line-clamp-2 max-w-[590px] text-[13px]" style={{ color: 'var(--vora-text-secondary)' }}>{overview}</p>
                <div className="absolute bottom-3 right-11 flex gap-2"><HeroChip tone="accent">4K</HeroChip><HeroChip>English 5.1</HeroChip></div>
            </div>
            <div className="relative space-y-4 [--vora-row-gutter:56px]">{children}</div>
        </div>
    );
}

export function TvTitlePage() {
    return (
        <TvDetail backdropUrl={MOVIE.backdropUrl} title={MOVIE.title} facts={`${MOVIE.year}  ·  1h 52m  ·  ${GENRES}`} rating="PG-13" playLabel="Play" overview={MOVIE_OVERVIEW}>
            <CastAndExtras Row={AppRow} />
            <AppRow title="More like this">{OTHER_MOVIES.map(title => <RowCard key={title.title} title={title} />)}</AppRow>
        </TvDetail>
    );
}

export function TvSeasonPage() {
    const [seasonId, setSeasonId] = useState<string | undefined>(SEASONS[0].id);
    const [episode, setEpisode] = useState(PREVIEW_EPISODES[1]);
    const season = SEASONS.find(({ id }) => id === seasonId);
    const pills = <SeasonPills seasons={SEASONS} currentId={seasonId} onPick={({ id }) => setSeasonId(id)} showTitle={SHOW.title} showIsCurrent={!season} onPickShow={() => setSeasonId(undefined)} />;
    if (!season) {
        return (
            <TvDetail backdropUrl={SHOW.backdropUrl} pills={pills} title={SHOW.title} facts={`${SHOW.year}  ·  ${GENRES}`} rating="TV-14" playLabel="Resume S1 E2" overview={SHOW_OVERVIEW}>
                <AppRow title="Seasons">{SEASONS.map(item => <SeasonCard key={item.id} season={item} onPick={() => setSeasonId(item.id)} />)}</AppRow>
            </TvDetail>
        );
    }
    return (
        <TvDetail
            backdropUrl={episode.imageUrl}
            pills={pills}
            title={SHOW.title}
            subtitle={episode.title}
            facts={`S${season.seasonNumber} E${PREVIEW_EPISODES.indexOf(episode) + 1}  ·  48m  ·  ${GENRES}`}
            rating="TV-14"
            overview={episode.overview}
        >
            <AppRow title="Episodes">
                {PREVIEW_EPISODES.map((item, index) => (
                    <MediaRowItem key={item.title}>
                        <div style={{ width: 'calc(184px * var(--vora-row-scale))' }}>
                            <MediaCard
                                title={item.title}
                                badge={<CornerChip label={`E${index + 1}`} watched={index === 0} />}
                                imageUrl={item.imageUrl}
                                uncachedImage
                                shape="still"
                                fill
                                selected={item === episode}
                                progressPercent={index === 1 ? 40 : undefined}
                                onClick={() => setEpisode(item)}
                            />
                        </div>
                    </MediaRowItem>
                ))}
            </AppRow>
        </TvDetail>
    );
}
