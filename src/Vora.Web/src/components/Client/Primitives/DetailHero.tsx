import { useRef, useState, type ReactNode } from 'react';
import CinematicBackdrop from './CinematicBackdrop';
import ActionMenu from './ActionMenu';
import type { MenuEntry, MenuPoint } from './menuEntries';
import ArtImage from './ArtImage';
import ExpandableText from './ExpandableText';
import { thumbUrl } from '../../../utils/thumbnails';

export type DetailHeroPosterShape = 'poster' | 'still' | 'square';

interface DetailHeroProps {
    backdropSrc?: string | null;
    // Plays in place of the backdrop image, inside its edge fade.
    backdropVideo?: ReactNode;
    // Controls for that video (its mute button), over the backdrop's top
    // right corner.
    backdropControls?: ReactNode;
    softBackdrop?: boolean;
    transitionKey?: string | number;
    posterSrc?: string | null;
    posterShape?: DetailHeroPosterShape;
    posterPlaceholderIcon?: ReactNode;
    eyebrow?: ReactNode;
    title: string;
    // The title treatment: the title drawn as artwork. Shown in place of the
    // text when the item has one.
    logoUrl?: string | null;
    titleSuffix?: ReactNode;
    subtitle?: ReactNode;
    chips?: ReactNode;
    ratings?: ReactNode;
    credits?: ReactNode;
    actions?: ReactNode;
    notice?: ReactNode;
    overview?: string | null;
    // Clamps the overview to this many lines, with Show more when it runs
    // longer, and holds that much room, so a page that swaps what the hero
    // describes (a season's selected episode) does not move everything below it.
    overviewLines?: number;
    // Above the title: the season pills on a season page.
    topContent?: ReactNode;
    // The hero swaps what it describes (a season page's selected episode), and
    // its file chips, ratings and age rating arrive a moment after the rest.
    // Hold their room so the hero, which centres its content, does not jump as
    // they come and go.
    steady?: boolean;
    // Resolution / audio / subtitle chips, in the hero's bottom-right corner.
    techChips?: ReactNode;
}

// The chip used for every hero fact — runtime, content rating, resolution,
// codec, provider state. `tone="accent"` marks the one fact worth calling out
// (the resolution on a local item, "In your library" on a discovery item).
export function HeroChip({ children, tone = 'neutral' }: { children: ReactNode; tone?: 'neutral' | 'accent' }) {
    const accent = tone === 'accent';
    return (
        <span
            className={`rounded-md border px-2.5 py-1 text-xs backdrop-blur-md ${accent
                ? 'border-[var(--vora-accent-500)] bg-[var(--vora-accent-500)] font-semibold text-[var(--vora-accent-contrast)]'
                : 'vora-glass-control border-[var(--vora-border-strong)] bg-[color-mix(in_srgb,var(--vora-bg-canvas)_60%,transparent)] font-medium text-[var(--vora-text-primary)]'}`}
        >
            {children}
        </span>
    );
}

// A hero chip that opens a menu of choices, like Plex's version, audio and
// subtitle pickers: the chip shows what is in use and the menu changes it. With
// nothing else to choose it stays a plain chip.
export function HeroChoiceChip({ label, title, entries, tone = 'neutral' }: {
    label: ReactNode;
    title: string;
    entries: MenuEntry[];
    tone?: 'neutral' | 'accent';
}) {
    const button = useRef<HTMLButtonElement>(null);
    const [openAt, setOpenAt] = useState<MenuPoint | null>(null);

    if (entries.filter(entry => entry.kind === 'choice').length < 2) return <HeroChip tone={tone}>{label}</HeroChip>;

    const open = () => {
        const box = button.current?.getBoundingClientRect();
        if (box) setOpenAt({ x: box.left, y: box.bottom + 6 });
    };

    return (
        <>
            <button
                ref={button}
                type="button"
                aria-haspopup="menu"
                aria-expanded={openAt !== null}
                aria-label={title}
                data-tone={tone}
                data-open={openAt !== null}
                onClick={open}
                className="vora-hero-chip-button inline-flex cursor-pointer items-center gap-1 rounded-[var(--vora-shape-button)] px-2.5 py-1 text-xs font-medium backdrop-blur-md"
            >
                {label}
                <svg aria-hidden="true" width="10" height="10" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2.5" strokeLinecap="round" strokeLinejoin="round">
                    <path d="m6 9 6 6 6-6" />
                </svg>
            </button>
            {openAt && <ActionMenu at={openAt} title={title} entries={entries} onClose={() => setOpenAt(null)} />}
        </>
    );
}

// A square icon action in the hero's button row. `active` is the
// on-state (Mark as watched once watched).
export function HeroIconButton({ label, active, onClick, children }: {
    label: string;
    active?: boolean;
    onClick: () => void;
    children: ReactNode;
}) {
    return (
        <button
            type="button"
            onClick={onClick}
            title={label}
            aria-label={label}
            aria-pressed={active}
            data-filled={active || undefined}
            className={`vora-focus-fill vora-icon-button-square inline-flex h-12 w-12 cursor-pointer items-center justify-center border p-0 backdrop-blur-md transition-colors ${active ? 'border-[var(--vora-accent-500)] bg-[var(--vora-accent-500)] text-[var(--vora-accent-contrast)]' : 'vora-glass-control border-[var(--vora-border-strong)] text-[var(--vora-text-primary)] bg-[color-mix(in_srgb,var(--vora-bg-raised)_72%,transparent)] hover:bg-[linear-gradient(var(--vora-accent-soft),var(--vora-accent-soft))]'}`}
        >
            {children}
        </button>
    );
}

export function HeroMoreButton({ title, entries }: { title: string; entries: MenuEntry[] }) {
    const holder = useRef<HTMLSpanElement>(null);
    const [openAt, setOpenAt] = useState<MenuPoint | null>(null);
    return (
        <span ref={holder} className="inline-flex">
            <HeroIconButton
                label="More"
                onClick={() => {
                    const box = holder.current?.getBoundingClientRect();
                    if (box) setOpenAt({ x: box.left, y: box.bottom + 6 });
                }}
            >
                <svg aria-hidden="true" width="20" height="20" viewBox="0 0 24 24" fill="currentColor"><path d="M6 10a2 2 0 100 4 2 2 0 000-4zm6 0a2 2 0 100 4 2 2 0 000-4zm6 0a2 2 0 100 4 2 2 0 000-4z" /></svg>
            </HeroIconButton>
            {openAt && <ActionMenu at={openAt} title={title} entries={entries} onClose={() => setOpenAt(null)} />}
        </span>
    );
}

export function HeroProgress({ percent, children }: { percent: number; children: ReactNode }) {
    return (
        <div className="mt-4 max-w-sm max-md:group-data-[centered]/hero:mx-auto">
            <div className="h-1 overflow-hidden rounded-full" style={{ background: 'var(--vora-border-strong)' }}>
                <div className="h-full" style={{ width: `${Math.max(1, percent)}%`, background: 'var(--vora-accent-500)' }} />
            </div>
            <p className="m-0 mt-2 text-sm" style={{ color: 'var(--vora-text-secondary)' }}>{children}</p>
        </div>
    );
}

// The labelled facts under the hero's rating row — director, genres, studio.
// Shared so a title reads the same whether it came from the library or from a
// discovery provider. Rows with nothing to show are dropped entirely.
//
// Names are capped: TMDB credits the whole Directing department on some films
// (assistant and second-unit directors included), which turns a one-line credit
// into a paragraph. Library items were scanned that way too, so the cap has to
// live here rather than only in the provider.
const MAX_CREDIT_NAMES = 3;
const NO_OVERVIEW = 'No overview available.';

function creditLine(names: string[]): string {
    if (names.length <= MAX_CREDIT_NAMES) return names.join(', ');
    return `${names.slice(0, MAX_CREDIT_NAMES).join(', ')} +${names.length - MAX_CREDIT_NAMES} more`;
}

export function HeroCredits({ directors, genres, studios, others }: {
    directors?: string[];
    genres?: string[];
    studios?: string[];
    others?: { label: string; value?: ReactNode }[];
}) {
    const rows: { label: string; value: ReactNode; title?: string }[] = (others ?? []).flatMap(({ label, value }) => (value ? [{ label, value }] : []));
    if (directors && directors.length > 0) {
        rows.push({ label: directors.length > 1 ? 'Directors' : 'Director', value: creditLine(directors), title: directors.join(', ') });
    }
    if (genres && genres.length > 0) rows.push({ label: 'Genres', value: genres.join(', ') });
    if (studios && studios.length > 0) {
        rows.push({ label: studios.length > 1 ? 'Studios' : 'Studio', value: creditLine(studios), title: studios.join(', ') });
    }
    if (rows.length === 0) return null;

    return (
        <dl className={`mt-5 grid max-w-3xl gap-x-4 gap-y-1.5 ${others ? 'max-md:w-fit max-md:text-left max-md:group-data-[centered]/hero:mx-auto' : ''}`} style={{ gridTemplateColumns: 'auto 1fr' }}>
            {rows.map(row => (
                <div key={row.label} className="contents">
                    <dt
                        className="font-semibold uppercase tracking-wider"
                        style={{ color: 'var(--vora-text-muted)', fontSize: 'var(--vora-card-caption-size)', lineHeight: 1.6 }}
                    >
                        {row.label}
                    </dt>
                    <dd className="m-0 text-sm" style={{ color: 'var(--vora-text-secondary)', lineHeight: 1.6 }} title={row.title}>{row.value}</dd>
                </div>
            ))}
        </dl>
    );
}

// The top block of every detail page — the local media details page and the
// discovery details page both render this, so a title looks the same whether
// it's in the library or not. Pages differ only in what they pass to `actions`:
// local items get Play/Quality/Watched, discovery items get Add to Watchlist.
//
// The backdrop is laid beside the content rather than behind it: it occupies
// the right of the header and dissolves at its left and bottom edges (see
// CinematicBackdrop's 'edge' mask) so it melts into the page instead of ending
// on a hard line.
export default function DetailHero({
    backdropSrc, backdropVideo, backdropControls, softBackdrop, transitionKey, posterSrc, posterShape = 'poster', posterPlaceholderIcon,
    eyebrow, title, logoUrl, titleSuffix, subtitle,
    chips, ratings, credits, actions, notice, overview, overviewLines, topContent, steady, techChips,
}: DetailHeroProps) {
    const isStill = posterShape === 'still';
    const isSquare = posterShape === 'square';
    const [failedLogo, setFailedLogo] = useState<string | null>(null);
    const logo = logoUrl && logoUrl !== failedLogo ? logoUrl : null;

    return (
        <header data-vora-title-page="" className="relative grid" style={{ minHeight: '22rem' }}>
            <div
                data-testid="hero-backdrop"
                className="pointer-events-none absolute right-0 top-0 z-0 aspect-video w-full lg:w-[min(64%,calc(60vh*16/9),calc(40rem*16/9))]"
            >
                <CinematicBackdrop
                    src={backdropSrc}
                    intensity="detail"
                    mask="edge"
                    parallax
                    fill
                    soft={softBackdrop}
                    transitionKey={transitionKey}
                >
                    {backdropVideo}
                </CinematicBackdrop>
            </div>

            <div
                data-testid="hero-backdrop-spacer"
                aria-hidden="true"
                className="col-start-1 row-start-1 lg:pt-[min(36%,60vh,40rem)]"
            />

            <div className={`relative z-10 col-start-1 row-start-1 flex flex-col justify-center px-12 max-md:px-4 pb-6 pt-6 ${techChips || steady ? 'lg:pb-16' : ''}`}>
                <div className={`grid gap-8 max-md:gap-5 lg:items-center ${isStill ? 'lg:grid-cols-[16rem_1fr] xl:grid-cols-[20rem_1fr]' : isSquare ? 'lg:grid-cols-[18rem_1fr]' : 'lg:grid-cols-[12.5rem_1fr]'}`}>
                    <div className={`shrink-0 ${isStill ? 'max-md:w-60' : isSquare ? 'max-md:mx-auto max-md:w-60' : 'max-md:w-28'}`}>
                        <div
                            className={`relative overflow-hidden ${isStill ? 'aspect-video' : isSquare ? 'aspect-square' : 'aspect-[2/3]'}`}
                            style={{
                                borderRadius: 'var(--vora-shape-card)',
                                boxShadow: 'var(--vora-shadow-lg)',
                                border: '1px solid var(--vora-card-border, var(--vora-border-subtle))',
                                background: 'var(--vora-bg-surface)',
                                maxWidth: isStill ? '20rem' : isSquare ? '18rem' : '12.5rem',
                            }}
                        >
                            <ArtImage
                                src={posterSrc}
                                alt={title}
                                variant={isStill ? 'still' : 'poster'}
                                placeholderIcon={posterPlaceholderIcon}
                                imgClassName={`h-full w-full ${isStill ? 'object-contain' : 'object-cover'}`}
                            />
                        </div>
                    </div>

                    <div data-centered={isSquare || undefined} className={`group/hero min-w-0 ${isSquare ? 'max-md:text-center' : ''}`}>
                        {topContent && <div className="mb-4">{topContent}</div>}

                        {eyebrow && (
                            <div className="text-xs font-semibold uppercase tracking-wider" style={{ color: 'var(--vora-accent-text)' }}>
                                {eyebrow}
                            </div>
                        )}

                        {logo ? (
                            <h1 className="m-0 mt-2">
                                <img
                                    src={thumbUrl(logo, 780, 'logo')}
                                    alt={title}
                                    onError={() => setFailedLogo(logo)}
                                    className="block w-auto max-w-full object-contain object-left"
                                    style={{ maxHeight: 'clamp(3.5rem, 7vw, 5.5rem)' }}
                                />
                            </h1>
                        ) : (
                            <h1
                                className="m-0 mt-2 font-semibold"
                                style={{ color: 'var(--vora-text-primary)', fontSize: 'clamp(1.75rem, 3vw, 2.25rem)', lineHeight: 1.05, letterSpacing: '-0.02em' }}
                            >
                                {title}
                            </h1>
                        )}

                        {subtitle && (
                            <div className="mt-2 text-lg" style={{ color: 'var(--vora-text-secondary)' }}>
                                {subtitle}
                            </div>
                        )}

                        {titleSuffix && (
                            <div className="mt-1 text-sm font-semibold" style={{ color: 'var(--vora-accent-text)' }}>
                                {titleSuffix}
                            </div>
                        )}

                        {(chips || steady) && <div data-testid="hero-facts" className={`mt-4 flex flex-wrap items-center gap-2 ${isSquare ? 'max-md:justify-center' : ''} ${steady ? 'min-h-[calc(1.5rem+2px)]' : ''}`}>{chips}</div>}

                        {ratings && <div data-testid="hero-ratings" className={`mt-3 flex flex-wrap items-center gap-x-5 gap-y-2 ${isSquare ? 'max-md:justify-center' : ''} ${steady ? 'min-h-7' : 'empty:hidden'}`}>{ratings}</div>}

                        {credits}

                        {actions && <div className={`mt-5 flex flex-wrap items-center gap-3 ${isSquare ? 'max-md:justify-center' : ''}`}>{actions}</div>}

                        {notice}

                        <div className="mt-5 max-w-3xl text-[0.9375rem] leading-relaxed" style={{ color: 'var(--vora-text-secondary)' }}>
                            {overviewLines ? (
                                <ExpandableText data-testid="hero-overview" text={overview || NO_OVERVIEW} lines={overviewLines} reserveSpace />
                            ) : (
                                <p data-testid="hero-overview" className="m-0">{overview || NO_OVERVIEW}</p>
                            )}
                        </div>

                        {(techChips || steady) && (
                            <div data-testid="hero-tech-chips" className={`mt-4 flex flex-wrap items-center gap-2 lg:absolute lg:bottom-6 lg:right-12 lg:mt-0 lg:justify-end ${steady ? 'min-h-8 lg:min-h-0' : ''}`}>
                                {techChips}
                            </div>
                        )}
                    </div>
                </div>
            </div>

            {backdropControls && (
                <div data-testid="hero-backdrop-controls" className="absolute right-12 top-[calc(var(--vora-bar-room,0px)+1.5rem)] z-20 flex gap-2 max-md:right-4 max-md:top-[calc(var(--vora-bar-room,0px)+1rem)]">
                    {backdropControls}
                </div>
            )}
        </header>
    );
}
