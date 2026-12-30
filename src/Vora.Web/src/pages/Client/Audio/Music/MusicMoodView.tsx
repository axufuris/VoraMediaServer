import { useCallback, useEffect, useRef, useState } from 'react';
import { musicService, type ArtistTrackVM, type MoodTracksVM, type MusicSource } from '../../../../api/Music/musicService';
import { ShuffleIcon } from '../../../../components/Client/Primitives/ActionIcons';
import BrowseTile from './BrowseTile';
import MusicTrackRow from './MusicTrackRow';
import ListPlayButton from '../../../../components/Music/ListPlayButton';
import ListStickyBar from '../../../../components/Music/ListStickyBar';
import { useScrolledPast } from '../../../../hooks/useScrolledPast';
import type { MusicResumePoint } from '../../../../hooks/useMusicResumePoint';
import { useNowPlaying, useScrollToPlaying } from '../../../../hooks/useNowPlaying';
import { useLoadMoreOnScroll } from '../../../../hooks/useLoadMoreOnScroll';
import Button from '../../../../components/Client/Primitives/Button';

const MOOD_PAGE_SIZE = 100;
const MOOD_SHUFFLE_SIZE = 100;

interface MusicMoodViewProps {
    mood: string;
    serverId?: string;
    refreshKey: number;
    isShuffled: boolean;
    toggleShuffle: () => void;
    playArtistTrackList: (tracks: ArtistTrackVM[], startIndex: number, source?: MusicSource) => void;
    formatDuration: (seconds?: number) => string;
    onMissing: () => void;
    resume?: MusicResumePoint | null;
    onResume?: () => void;
}

const songCount = (count: number) => `${count.toLocaleString()} ${count === 1 ? 'song' : 'songs'}`;

export default function MusicMoodView({
    mood,
    serverId,
    refreshKey,
    isShuffled,
    toggleShuffle,
    playArtistTrackList,
    formatDuration,
    onMissing,
    resume,
    onResume,
}: MusicMoodViewProps) {
    const source: MusicSource = { type: 'Mood', id: mood };
    const nowPlaying = useNowPlaying(source);
    const scrollToPlaying = useScrollToPlaying(nowPlaying);
    const [headerRef, headerGone] = useScrolledPast<HTMLDivElement>();
    const [page, setPage] = useState<MoodTracksVM | null>(null);
    const [tracks, setTracks] = useState<ArtistTrackVM[]>([]);
    const [isLoading, setIsLoading] = useState(true);
    const [isLoadingMore, setIsLoadingMore] = useState(false);
    const [error, setError] = useState<string | null>(null);

    useEffect(() => {
        let cancelled = false;
        queueMicrotask(() => {
            if (cancelled) return;
            setIsLoading(true);
            setError(null);
        });
        musicService.getMoodTracks(mood, 0, MOOD_PAGE_SIZE, serverId)
            .then(result => {
                if (cancelled) return;
                if (!result) {
                    onMissing();
                    return;
                }
                setPage(result);
                setTracks(result.tracks);
            })
            .catch(() => { if (!cancelled) setError('Could not load this mood. Try again in a moment.'); })
            .finally(() => { if (!cancelled) setIsLoading(false); });
        return () => { cancelled = true; };
    }, [mood, serverId, refreshKey, onMissing]);

    const loading = useRef(false);
    const hasMore = page !== null && tracks.length < page.totalCount;
    const loadMore = useCallback(async () => {
        if (loading.current) return;
        loading.current = true;
        setIsLoadingMore(true);
        try {
            const next = await musicService.getMoodTracks(mood, tracks.length, MOOD_PAGE_SIZE, serverId);
            if (next) setTracks(current => [...current, ...next.tracks.filter(t => !current.some(c => c.id === t.id))]);
        } catch {
            setError('Could not load more songs. Try again in a moment.');
        } finally {
            loading.current = false;
            setIsLoadingMore(false);
        }
    }, [mood, serverId, tracks.length]);
    const loadMoreOnScroll = useLoadMoreOnScroll(hasMore && !error, () => { void loadMore(); });

    const playFromStart = () => {
        if (isShuffled) toggleShuffle();
        playArtistTrackList(tracks, 0, source);
    };

    const shuffle = async () => {
        try {
            const shuffled = await musicService.getMoodShuffle(mood, MOOD_SHUFFLE_SIZE, serverId);
            if (shuffled.length === 0) return;
            if (!isShuffled) toggleShuffle();
            playArtistTrackList(shuffled, 0, source);
        } catch {
            setError('Could not shuffle this mood. Try again in a moment.');
        }
    };

    if (isLoading && !page) {
        return <div className="text-[var(--vora-text-muted)] py-12 text-center">Loading mood...</div>;
    }
    if (!page) {
        return <div className="text-[var(--vora-text-muted)] py-12 text-center">{error ?? 'Mood not found.'}</div>;
    }

    return (
        <div data-music-list="">
            <ListStickyBar visible={headerGone && tracks.length > 0} title={page.name}>
                <ListPlayButton source={source} resume={resume} onPlay={playFromStart} onResume={onResume} compact />
            </ListStickyBar>
            <div ref={headerRef} className="flex flex-col sm:flex-row items-center sm:items-end gap-4 sm:gap-6 mb-8 pb-6 border-b border-[var(--vora-border-subtle)] text-center sm:text-left">
                <BrowseTile name={page.name} artworkUrl={page.tracks[0]?.albumArtworkUrl} className="shrink-0 !w-32 sm:!w-40" />
                <div className="flex-1 min-w-0">
                    <div className="text-xs uppercase tracking-widest text-[var(--vora-text-secondary)] font-bold mb-1">Mood</div>
                    <h2 className="text-3xl sm:text-4xl font-bold text-[var(--vora-text-primary)] truncate">{page.name}</h2>
                    <p className="text-sm text-[var(--vora-text-secondary)] mt-2">{songCount(page.totalCount)}, most listened first</p>
                    {tracks.length > 0 && (
                        <div className="flex flex-wrap items-center gap-2 mt-4 justify-center sm:justify-start">
                            <ListPlayButton
                                source={source}
                                resume={resume}
                                onPlay={playFromStart}
                                onResume={onResume}
                            />
                            <Button variant="secondary" size="sm"
                                type="button"
                                onClick={shuffle}
                            >
                                <ShuffleIcon size={16} />
                                Shuffle
                            </Button>
                        </div>
                    )}
                </div>
            </div>

            {error && <p role="alert" className="mb-4 text-sm text-[var(--vora-danger-text)]">{error}</p>}

            {tracks.length === 0 ? (
                <div className="text-[var(--vora-text-muted)] py-12 text-center bg-[var(--vora-bg-sunken)] border border-[var(--vora-border-subtle)] rounded-lg">
                    No songs you can play have this mood.
                </div>
            ) : (
                <div className="space-y-1">
                    {tracks.map((t, idx) => (
                        <MusicTrackRow
                            key={t.id}
                            track={t}
                            position={idx + 1}
                            onPlay={() => playArtistTrackList(tracks, idx, source)}
                            formatDuration={formatDuration}
                            playing={t.id === nowPlaying.trackId ? { isPlaying: nowPlaying.isPlaying, rowRef: scrollToPlaying } : undefined}
                        />
                    ))}
                </div>
            )}

            {hasMore && (
                <div ref={loadMoreOnScroll} className="mt-6 flex justify-center">
                    <Button variant="secondary" size="sm"
                        type="button"
                        onClick={loadMore}
                        disabled={isLoadingMore}
                    >
                        {isLoadingMore ? 'Loading…' : `Show more (${(page.totalCount - tracks.length).toLocaleString()} left)`}
                    </Button>
                </div>
            )}
        </div>
    );
}
