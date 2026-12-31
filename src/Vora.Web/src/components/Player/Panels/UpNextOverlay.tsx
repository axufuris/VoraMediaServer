import { useEffect, useRef } from 'react';
import type { UpNextItemVM, UpNextResultVM } from '../../../api/Media/mediaService';
import MediaCard from '../../Client/Primitives/MediaCard';
import MediaRow, { MediaRowItem } from '../../Client/Primitives/MediaRow';
import { useUpNextAutoPlay } from '../useUpNextAutoPlay';
import { seasonEpisodeLabel } from '../../../utils/seasonLabel';
import Button from '../../Client/Primitives/Button';
import IconButton from '../../Client/Primitives/IconButton';

interface CurrentMediaSummary {
    title: string;
    subtitle?: string;
}

interface UpNextOverlayProps {
    currentMedia: CurrentMediaSummary;
    upNextData: UpNextResultVM | null;
    onPlayNext: (item: UpNextItemVM) => Promise<void>;
    onClose: () => void;
    // A show has no video of its own, so picking one opens its page.
    onOpenShow: (item: UpNextItemVM) => void;
    // The profile plays the next episode by itself, and the viewer has not
    // cancelled it for this one.
    autoPlay?: boolean;
    // The item has finished; with autoPlay on, the next one starts once the
    // card has been up for ten seconds.
    finished?: boolean;
    secondsLeft?: number;
    onCancelAutoPlay?: () => void;
}

// Both headings are a row with room for the Cancel button (h-14) over their
// rule, so "Up next" with its countdown and Cancel sits level with "Currently
// playing", and the video tile (top-38 in GlobalVideoPlayer) and the next
// item's artwork both start 16px under the rule.
const HEADING_ROW = 'mb-4 flex h-14 items-center justify-between gap-3';
const HEADING_RULE = { borderBottom: '1px solid var(--vora-border-subtle)' };

// The next item's artwork is drawn the size of the Currently playing video
// beside it (w-96, 16:9); a poster takes that height. The artwork is the one
// thing to focus or click, ringed like any tile, and the text sits beside it on
// the overlay with no card around them.
function NextItem({ item, onPlay }: { item: UpNextItemVM; onPlay: (item: UpNextItemVM) => Promise<void> }) {
    const isEpisode = item.type === 'Episode';
    return (
        <div className="flex flex-wrap items-start gap-x-8 gap-y-4 max-md:flex-col">
            <div data-testid="up-next-art" className={`shrink-0 ${isEpisode ? 'w-96 max-md:w-full' : 'w-36 max-md:w-32'}`}>
                <MediaCard
                    title={item.title}
                    imageUrl={item.posterUrl}
                    shape={isEpisode ? 'still' : 'poster'}
                    fill
                    hideCaption
                    playBadge
                    navId={item.id}
                    onClick={() => { void onPlay(item); }}
                />
            </div>
            <div className="min-w-64 flex-1 max-md:min-w-0">
                {isEpisode && (
                    <p className="m-0 mb-2 text-sm font-bold uppercase tracking-widest" style={{ color: 'var(--vora-accent-text)' }}>
                        {item.tvShowTitle}{item.seasonNumber != null && item.episodeNumber != null && ` · ${seasonEpisodeLabel(item.seasonNumber, item.episodeNumber, { endEpisodeNumber: item.endEpisodeNumber })}`}
                    </p>
                )}
                <h3 className="m-0 mb-3 line-clamp-2 text-3xl font-semibold max-md:text-xl" style={{ color: 'var(--vora-text-primary)', letterSpacing: '-0.01em' }}>{item.title}</h3>
                {item.overview && <p className="m-0 line-clamp-5 leading-relaxed" style={{ color: 'var(--vora-text-secondary)' }}>{item.overview}</p>}
            </div>
        </div>
    );
}

export default function UpNextOverlay({ currentMedia, upNextData, onPlayNext, onClose, onOpenShow, autoPlay = false, finished = false, secondsLeft = 0, onCancelAutoPlay }: UpNextOverlayProps) {
    const nextItem = upNextData?.nextItem;
    const countingDown = autoPlay && !!nextItem;
    const countdown = useUpNextAutoPlay({ countingDown, finished, secondsLeft, nextItem, onPlayNext });
    const columnRef = useRef<HTMLDivElement>(null);
    const tookFocusRef = useRef(false);

    useEffect(() => {
        if (tookFocusRef.current) return;
        const first = columnRef.current?.querySelector<HTMLElement>('[data-nav-id]');
        if (!first) return;
        tookFocusRef.current = true;
        first.focus({ preventScroll: true });
    }, [upNextData]);

    return (
        <div
            className="absolute inset-0 z-10 flex animate-fade-in overflow-hidden px-20 py-0 backdrop-blur-md max-md:px-4"
            style={{ background: 'linear-gradient(135deg, color-mix(in srgb, var(--vora-bg-canvas) 92%, transparent), color-mix(in srgb, var(--vora-bg-sunken) 95%, transparent))' }}
        >
            <div className="absolute left-20 top-20 w-96 max-md:hidden">
                <div className={HEADING_ROW} style={HEADING_RULE}>
                    <h2 className="m-0 text-2xl font-semibold tracking-wide" style={{ color: 'var(--vora-text-primary)', letterSpacing: '-0.01em' }}>
                        Currently playing
                    </h2>
                </div>
            </div>

            <div className="absolute left-20 top-98 w-96 max-md:left-48 max-md:right-16 max-md:top-6 max-md:w-auto">
                <h3 className="m-0 truncate text-xl font-semibold max-md:text-base" style={{ color: 'var(--vora-text-primary)' }}>{currentMedia.title}</h3>
                {currentMedia.subtitle && <p className="m-0 mt-1 truncate text-sm" style={{ color: 'var(--vora-text-muted)' }}>{currentMedia.subtitle}</p>}
            </div>

            {/* The column scrolls, so it clips; the room on its left (and on
                both sides on a phone, where it has no padding) lets a focused
                card's outline in the rows show whole. */}
            <div ref={columnRef} className="ml-auto flex h-full w-[calc(60%+0.25rem)] flex-col overflow-y-auto pl-1 pr-4 pt-20 max-md:-mx-1 max-md:w-[calc(100%+0.5rem)] max-md:px-1 max-md:pt-32">
                {upNextData?.nextItem && (
                    <div className="mb-12 max-md:mb-8">
                        <div className={HEADING_ROW} style={HEADING_RULE}>
                            <h2 className="m-0 text-2xl font-semibold tracking-wide max-md:text-xl" style={{ color: 'var(--vora-text-primary)', letterSpacing: '-0.01em' }}>
                                Up next
                            </h2>
                            {countingDown && (
                                <div className="flex items-center gap-3">
                                    <span role="status" className="text-sm font-medium tabular-nums" style={{ color: 'var(--vora-text-secondary)' }}>
                                        {countdown.starting ? 'Starting…' : `Playing in ${Math.ceil(countdown.secondsLeft)}s`}
                                    </span>
                                    {!countdown.starting && onCancelAutoPlay && (
                                        <Button variant="secondary" type="button" onClick={onCancelAutoPlay}>
                                            Cancel
                                        </Button>
                                    )}
                                </div>
                            )}
                        </div>
                        <NextItem item={upNextData.nextItem} onPlay={onPlayNext} />
                    </div>
                )}

                {upNextData?.relatedLists.map((list, index) => (
                    <MediaRow key={`${index}-${list.title}`} title={list.title} variant="section" className="mb-6">
                        {list.items.map(item => (
                            <MediaRowItem key={item.id}>
                                <MediaCard
                                    item={item}
                                    imageUrl={item.posterUrl}
                                    shape={item.type === 'Episode' ? 'still' : 'poster'}
                                    onClick={() => {
                                        if (item.type === 'TvShow') onOpenShow(item);
                                        else void onPlayNext(item);
                                    }}
                                />
                            </MediaRowItem>
                        ))}
                    </MediaRow>
                ))}
            </div>

            <IconButton surface="glass"
                type="button"
                onClick={onClose}
                aria-label="Close up-next overlay"
                className="absolute right-12 top-8 z-50 h-12 w-12 text-[var(--vora-text-primary)] max-md:right-4 max-md:top-4 max-md:h-10 max-md:w-10"
            >
                <svg width="22" height="22" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2"><line x1="18" y1="6" x2="6" y2="18" /><line x1="6" y1="6" x2="18" y2="18" /></svg>
            </IconButton>
        </div>
    );
}
