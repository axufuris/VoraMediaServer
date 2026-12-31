import { useState, type ReactNode } from 'react';
import type { Season } from '../../../api/Media/mediaService';
import { ActionMenuList } from '../../Client/Primitives/ActionMenu';
import { BookmarkIcon, CheckIcon, MoreIcon, PlayIcon, StarIcon } from '../../Client/Primitives/ActionIcons';
import Button from '../../Client/Primitives/Button';
import Chip from '../../Client/Primitives/Chip';
import DetailHero, { HeroChip, HeroCredits, HeroIconButton } from '../../Client/Primitives/DetailHero';
import HolidayBanner from '../../Client/Primitives/HolidayBanner';
import MediaCard from '../../Client/Primitives/MediaCard';
import MediaGrid from '../../Client/Primitives/MediaGrid';
import MediaRow, { MediaRowItem } from '../../Client/Primitives/MediaRow';
import { menuAction, menuChoice, menuHeading, menuSeparator } from '../../Client/Primitives/menuEntries';
import Switch from '../../Client/Primitives/Switch';
import Tabs from '../../Client/Primitives/Tabs';
import SeasonPills from '../../Media/SeasonPills';
import type { TemplateDevice } from '../../../theme/types';
import { PREVIEW_EPISODES, PREVIEW_TITLES } from './previewArt';
import { TextField } from '../../Client/Primitives/Field';

type PreviewTitle = typeof PREVIEW_TITLES[number];

const nothing = () => undefined;

const card = ({ title, year, imageUrl }: PreviewTitle, fill = false) => (
    <MediaCard key={title} title={title} captionLines={[year]} imageUrl={imageUrl} uncachedImage fill={fill} onClick={nothing} />
);

const inRow = (title: PreviewTitle) => <MediaRowItem key={title.title}>{card(title)}</MediaRowItem>;

export function HomePage({ device }: { device: TemplateDevice }) {
    const [tab, setTab] = useState('all');
    return (
        <div className="space-y-8 py-8 max-md:py-5">
            <div className="px-8 max-md:px-4">
                <HolidayBanner className="mb-3 md:hidden" />
                <h1 className="m-0 mb-5 text-3xl font-semibold max-md:text-2xl">Home</h1>
                <Tabs
                    active={tab}
                    onChange={setTab}
                    tabs={[{ key: 'all', label: 'Everything' }, { key: 'movies', label: 'Movies' }, { key: 'shows', label: 'TV Shows' }]}
                    actions={device === 'web' ? undefined : <HolidayBanner className="max-md:hidden" />}
                />
                <div className="mt-5 flex flex-wrap items-center gap-3">
                    <Button variant="primary">Play</Button>
                    <Button>More details</Button>
                </div>
            </div>
            <MediaRow title="Continue watching">
                {PREVIEW_EPISODES.map(({ title, imageUrl }, index) => (
                    <MediaRowItem key={title}>
                        <MediaCard title={title} captionLines={[`S1 · E${index + 1}`]} imageUrl={imageUrl} uncachedImage shape="still" progressPercent={70 - index * 12} onClick={nothing} />
                    </MediaRowItem>
                ))}
            </MediaRow>
            <MediaRow title="Recently added">{PREVIEW_TITLES.map(inRow)}</MediaRow>
        </div>
    );
}

export function LibraryPage() {
    const [tab, setTab] = useState('library');
    return (
        <div className="flex flex-col gap-6 px-8 py-8 max-md:px-4 max-md:py-5">
            <h1 className="m-0 text-3xl font-semibold max-md:text-2xl">Movies</h1>
            <Tabs
                active={tab}
                onChange={setTab}
                tabs={[{ key: 'library', label: 'Library' }, { key: 'collections', label: 'Collections' }, { key: 'recommendations', label: 'For You' }]}
            />
            <div className="flex flex-wrap items-center gap-2">
                <Chip size="lg" selected>Unwatched</Chip>
                <Chip size="lg">By name</Chip>
            </div>
            <MediaGrid>{[...PREVIEW_TITLES, ...PREVIEW_TITLES].map((title, index) => card({ ...title, title: index < PREVIEW_TITLES.length ? title.title : `${title.title} II` }, true))}</MediaGrid>
        </div>
    );
}

function HeroActions() {
    return (
        <>
            <Button variant="primary" size="lg"><PlayIcon />Play</Button>
            <HeroIconButton label="Add to watchlist" onClick={nothing}><BookmarkIcon /></HeroIconButton>
            <HeroIconButton label="Rate" onClick={nothing}><StarIcon /></HeroIconButton>
            <HeroIconButton label="Watched" active onClick={nothing}><CheckIcon bold /></HeroIconButton>
            <HeroIconButton label="More actions" onClick={nothing}><MoreIcon /></HeroIconButton>
        </>
    );
}

const facts = (text: string, rating: string) => (
    <>
        <span className="text-sm" style={{ color: 'var(--vora-text-secondary)' }}>{text}</span>
        <HeroChip>{rating}</HeroChip>
    </>
);

const FILE_FACTS = <><HeroChip tone="accent">4K</HeroChip><HeroChip>English 5.1</HeroChip></>;

export function TitlePage() {
    const [title, ...others] = PREVIEW_TITLES;
    return (
        <div className="pb-10">
            <DetailHero
                backdropSrc={title.imageUrl}
                posterSrc={title.imageUrl}
                title={title.title}
                chips={facts(`${title.year} · 1h 52m`, 'PG-13')}
                credits={<HeroCredits directors={['Mara Ellison']} genres={['Drama', 'Mystery']} />}
                actions={<HeroActions />}
                overview="The keeper of a small lighthouse finds a letter that was posted forty years ago, and sets out to deliver it."
                techChips={FILE_FACTS}
            />
            <div className="mt-8 px-12 max-md:px-4"><MediaRow title="More like this" variant="section">{others.map(inRow)}</MediaRow></div>
        </div>
    );
}

const SEASONS: Season[] = [1, 2, 3, 4].map(seasonNumber => ({ id: String(seasonNumber), seasonNumber, title: `Season ${seasonNumber}` }));

export function SeasonPage() {
    const [seasonId, setSeasonId] = useState<string | undefined>(SEASONS[0].id);
    const [episode, setEpisode] = useState(PREVIEW_EPISODES[0]);
    const show = PREVIEW_TITLES[3];
    const season = SEASONS.find(({ id }) => id === seasonId);
    const number = PREVIEW_EPISODES.indexOf(episode) + 1;
    return (
        <div className="pb-10">
            <DetailHero
                backdropSrc={episode.imageUrl}
                posterSrc={show.imageUrl}
                topContent={(
                    <SeasonPills
                        seasons={SEASONS}
                        currentId={seasonId}
                        onPick={picked => setSeasonId(picked.id)}
                        showTitle={show.title}
                        showIsCurrent={!season}
                        onPickShow={() => setSeasonId(undefined)}
                    />
                )}
                title={show.title}
                subtitle={season && episode.title}
                titleSuffix={season && `S${season.seasonNumber} · E${number}`}
                chips={facts(season ? '48m' : `${SEASONS.length} seasons`, 'TV-14')}
                actions={<HeroActions />}
                overview={season ? episode.overview : 'The last boat of the day is never empty, and its captain keeps a list of everyone who does not get off.'}
                overviewLines={3}
                techChips={season && FILE_FACTS}
            />
            <div className="mt-8 px-12 max-md:px-4">
                {season ? (
                    <MediaRow title="Episodes" variant="section">
                        {PREVIEW_EPISODES.map((item, index) => (
                            <MediaRowItem key={item.title}>
                                <MediaCard
                                    title={item.title}
                                    captionLines={[`Episode ${index + 1}`]}
                                    imageUrl={item.imageUrl}
                                    uncachedImage
                                    shape="still"
                                    selected={item === episode}
                                    isPlayed={index === 1}
                                    progressPercent={index === 2 ? 40 : undefined}
                                    onClick={() => setEpisode(item)}
                                />
                            </MediaRowItem>
                        ))}
                    </MediaRow>
                ) : (
                    <MediaRow title="Seasons" variant="section">
                        {SEASONS.map((item, index) => (
                            <MediaRowItem key={item.id}>
                                <MediaCard title={item.title} captionLines={['5 episodes']} imageUrl={PREVIEW_TITLES[index + 3].imageUrl} uncachedImage onClick={() => setSeasonId(item.id)} />
                            </MediaRowItem>
                        ))}
                    </MediaRow>
                )}
            </div>
        </div>
    );
}

const MENU = [
    menuHeading('audio', 'Audio'),
    menuChoice('english', 'English', true, nothing, '5.1'),
    menuChoice('french', 'French', false, nothing, 'Stereo'),
    menuSeparator('line'),
    menuAction('playlist', 'Add to playlist', nothing),
    menuAction('delete', 'Delete', nothing, 'danger'),
];

const STATUSES = ['success', 'warning', 'danger', 'info'] as const;
const STATUS_TEXT: Record<typeof STATUSES[number], string> = {
    success: 'Your request was approved.',
    warning: 'This server is nearly full.',
    danger: 'The server could not be reached.',
    info: 'A new episode airs on Friday.',
};

function Panel({ title, children }: { title: string; children: ReactNode }) {
    return (
        <section className="p-5" style={{ background: 'var(--vora-bg-surface)', border: '1px solid var(--vora-border-subtle)', borderRadius: 'var(--vora-radius-lg)' }}>
            <h2 className="m-0 mb-4 text-base font-semibold">{title}</h2>
            {children}
        </section>
    );
}

export function MenusPage() {
    const [isOn, setIsOn] = useState(true);
    return (
        <div className="flex flex-col gap-6 px-8 py-8 max-md:px-4 max-md:py-5">
            <h1 className="m-0 text-3xl font-semibold max-md:text-2xl">Settings</h1>
            <div className="grid grid-cols-2 gap-6 max-md:grid-cols-1">
                <Panel title="Playback">
                    <label className="block text-sm" style={{ color: 'var(--vora-text-secondary)' }}>
                        Name of this device
                        <TextField defaultValue="Living room" className="mt-1" />
                    </label>
                    <div className="mt-4 flex items-center justify-between gap-3 text-sm">
                        Play trailers on title pages
                        <Switch checked={isOn} onChange={setIsOn} aria-label="Play trailers on title pages" />
                    </div>
                    <p className="m-0 mt-4 text-sm" style={{ color: 'var(--vora-text-muted)' }}>Quiet text sits under a setting.</p>
                    <p className="m-0 mt-1 text-sm" style={{ color: 'var(--vora-text-disabled)' }}>This setting is turned off.</p>
                </Panel>
                <Panel title="Messages">
                    <div className="flex flex-col gap-2">
                        {STATUSES.map(status => (
                            <p
                                key={status}
                                className="m-0 flex items-center gap-2 px-3 py-2 text-sm"
                                style={{ background: `var(--vora-${status}-soft)`, color: `var(--vora-${status}-text)`, borderRadius: 'var(--vora-radius-md)' }}
                            >
                                <span aria-hidden="true" className="h-2 w-2 shrink-0 rounded-full" style={{ background: `var(--vora-${status}-500)` }} />
                                {STATUS_TEXT[status]}
                            </p>
                        ))}
                    </div>
                </Panel>
            </div>
            <div className="relative overflow-hidden" style={{ borderRadius: 'var(--vora-radius-lg)' }}>
                <div aria-hidden="true" className="absolute inset-0 flex">
                    {PREVIEW_TITLES.slice(0, 6).map(({ title, imageUrl }) => <img key={title} src={imageUrl} alt="" className="h-full min-w-0 flex-1 object-cover" />)}
                </div>
                <div className="vora-scrim relative flex flex-wrap items-center justify-center gap-10 p-10 max-md:p-5">
                    <div
                        className="vora-panel w-64 overflow-hidden rounded-xl"
                    >
                        <ActionMenuList entries={MENU} onSelected={nothing} />
                    </div>
                    <div
                        className="vora-panel w-full max-w-md rounded-[var(--vora-shape-dialog)] border-[var(--vora-border-subtle)] p-6 shadow-[var(--vora-shadow-overlay)]"
                    >
                        <h2 className="m-0 text-xl font-bold">Remove from watchlist?</h2>
                        <p className="m-0 mt-2 text-sm" style={{ color: 'var(--vora-text-secondary)' }}>You can add it again at any time.</p>
                        <div className="mt-6 flex justify-end gap-3">
                            <Button>Cancel</Button>
                            <Button variant="danger">Remove</Button>
                        </div>
                    </div>
                </div>
            </div>
        </div>
    );
}
