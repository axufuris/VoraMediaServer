import { useEffect, useState, useCallback } from 'react';
import { useParams, useNavigate } from 'react-router-dom';
import { discoveryService, type DiscoveryItemDetails, type DiscoveryRequestStatus, type Trailer, type Theater } from '../../../api/Discovery/discoveryService';
import { useDialog } from '../../../dialogs';
import MediaRow, { MediaRowItem } from '../../../components/Client/Primitives/MediaRow';
import CastRow from '../../../components/Client/Primitives/CastRow';
import VideoCard from '../../../components/Client/Primitives/VideoCard';
import DetailHero, { HeroChip, HeroCredits } from '../../../components/Client/Primitives/DetailHero';
import { watchlistService, type WatchlistRequestOutcome } from '../../../api/Watchlist/watchlistService';
import { useActionToast } from '../../../components/Admin/Primitives/ActionToast';
import { useWatchlistUpdated } from '../../../hooks/useWatchlistUpdated';
import RatingBadge from '../../../components/Client/Primitives/RatingBadge';
import TrailerOverlay from '../../../components/Client/Primitives/TrailerOverlay';
import { BookmarkIcon } from '../../../components/Client/Primitives/ActionIcons';
import { directorsFrom } from '../../../utils/credits';
import { profileIdForServer } from '../../../api/client';
import { formatRuntime } from '../../../utils/formatRuntime';
import { formatDate } from '../../../utils/serverTime';
import Button from '../../../components/Client/Primitives/Button';
import ReadingDetails from '../../../components/Discovery/ReadingDetails';
import { isReadingType } from '../../../utils/readingType';

function addedMessage(request: WatchlistRequestOutcome): string {
    if (request.requestStatus === 'Pending') return 'Added to watchlist · Awaiting administrator approval';
    if (request.requestStatus === 'Available') return 'Added to watchlist · Already in the library';
    if (request.autoApproved) return 'Added to watchlist · Automatically approved';
    return 'Added to watchlist · Requested';
}

export default function DiscoveryDetailsPage() {
    const { type } = useParams<{ type: string }>();
    return isReadingType(type) ? <ReadingDetails type={type} /> : <ScreenDetailsPage />;
}

function ScreenDetailsPage() {
    const dialog = useDialog();
    const { toast, showToast } = useActionToast();
    const { serverId, providerId, type, externalId } = useParams<{ serverId?: string, providerId: string, type: string, externalId: string }>();
    const navigate = useNavigate();

    const [details, setDetails] = useState<DiscoveryItemDetails | null>(null);
    const [inWatchlist, setInWatchlist] = useState(false);
    const [isLoading, setIsLoading] = useState(true);

    const [theaters, setTheaters] = useState<Theater[]>([]);
    const [isLoadingTheaters, setIsLoadingTheaters] = useState(false);

    const [autoLoad, setAutoLoad] = useState<boolean | null>(null);
    const [showtimesFetched, setShowtimesFetched] = useState(false);

    const [playingTrailer, setPlayingTrailer] = useState<Trailer | null>(null);

    const activeProfileId = profileIdForServer(serverId) ?? '';
    const [requestStatus, setRequestStatus] = useState<DiscoveryRequestStatus | null>(null);

    useEffect(() => {
        if (!providerId || !type || !externalId) return;

        const loadData = async () => {
            try {
                const [item, watched, status] = await Promise.allSettled([
                    discoveryService.getItemDetails(providerId, type, externalId, serverId),
                    activeProfileId ? watchlistService.check({ externalId, providerId }, serverId) : Promise.resolve(false),
                    activeProfileId ? discoveryService.getRequestStatus(externalId, type, serverId) : Promise.resolve(null),
                ]);
                if (item.status === 'rejected') throw item.reason;
                setDetails(item.value);
                if (watched.status === 'fulfilled') setInWatchlist(watched.value);
                else console.error("Failed to check the watchlist", watched.reason);
                if (status.status === 'fulfilled') setRequestStatus(status.value);
                else console.error("Failed to load the request status", status.reason);
            } catch (error) {
                console.error("Failed to load discovery details", error);
            } finally {
                setIsLoading(false);
            }
        };

        loadData();
    }, [providerId, type, externalId, serverId, activeProfileId]);

    // Added or removed on another device.
    useWatchlistUpdated(serverId, useCallback(() => {
        if (!providerId || !externalId) return;
        watchlistService.check({ externalId, providerId }, serverId)
            .then(setInWatchlist)
            .catch(() => { /* the bookmark keeps what it showed */ });
    }, [providerId, externalId, serverId]));

    useEffect(() => {
        discoveryService.getTheaterAutoLoad(serverId)
            .then(setAutoLoad)
            .catch(() => setAutoLoad(true)); // Fallback to true if network error
    }, [serverId]);

    const fetchTheaters = useCallback(async () => {
        if (!details || details.type !== 'Movie') return;
        setIsLoadingTheaters(true);
        try {
            const showtimeData = await discoveryService.getShowtimes(details.title, undefined, undefined, serverId);

            showtimeData.forEach(theater => {
                theater.showtimes.sort((a, b) => {
                    const parseTime = (t: string) => {
                        const m = t.match(/(\d+):(\d+)\s*(am|pm)/i);
                        if (!m) return 9999; // Push unknown formats to the end
                        let h = parseInt(m[1], 10);
                        if (m[3].toLowerCase() === 'pm' && h < 12) h += 12;
                        if (m[3].toLowerCase() === 'am' && h === 12) h = 0;
                        return (h * 60) + parseInt(m[2], 10);
                    };
                    return parseTime(a.time) - parseTime(b.time);
                });
            });

            setTheaters(showtimeData);
        } catch {
            console.error("Failed to load showtimes");
        } finally {
            setIsLoadingTheaters(false);
            setShowtimesFetched(true);
        }
    }, [details, serverId]);

    useEffect(() => {
        if (details && details.type === 'Movie' && autoLoad === true && !showtimesFetched && !isLoadingTheaters) {
            fetchTheaters();
        }
    }, [details, autoLoad, showtimesFetched, isLoadingTheaters, fetchTheaters]);

    const getShowtimeStatus = (timeStr: string) => {
        const match = timeStr.match(/(\d+):(\d+)\s*(am|pm)/i);
        if (!match) return 'future';

        let hours = parseInt(match[1], 10);
        const minutes = parseInt(match[2], 10);
        const period = match[3].toLowerCase();

        if (period === 'pm' && hours < 12) hours += 12;
        if (period === 'am' && hours === 12) hours = 0;

        const now = new Date();
        const showTime = new Date();
        showTime.setHours(hours, minutes, 0, 0);

        const diffMins = (showTime.getTime() - now.getTime()) / 1000 / 60;

        if (diffMins < 0) return 'past';
        if (diffMins <= 30) return 'soon';
        return 'future';
    };

    const handleToggleWatchlist = async () => {
        if (!details || !activeProfileId) return;

        const expectedDate = details.type === 'TvShow' && details.nextAirDate
            ? details.nextAirDate
            : details.releaseDate;

        try {
            const { inWatchlist: next, request } = await watchlistService.toggleWithRequest(
                { externalId: details.externalId, providerId: details.providerId },
                {
                    type: details.type,
                    title: details.title,
                    posterUrl: details.posterUrl,
                    // A show that is still airing bookmarks against its next
                    // episode rather than its original premiere.
                    expectedReleaseDate: expectedDate,
                    releaseDate: details.releaseDate,
                },
                serverId
            );
            setInWatchlist(next);
            if (next && request) {
                setRequestStatus(request.requestStatus);
                showToast(addedMessage(request));
            }
        } catch {
            await dialog.alert("Failed to update watchlist.");
        }
    };

    if (isLoading) return <div className="p-12 text-center text-[var(--vora-text-muted)] mt-16">Loading details...</div>;
    if (!details) return <div className="p-12 text-center text-[var(--vora-danger-500)] mt-16">Media details not found.</div>;

    const runtime = formatRuntime(details.runtimeMinutes);
    const runtimeLabel = runtime && details.type === 'TvShow' ? `${runtime} episodes` : runtime;

    return (
        <>
            <div className="relative min-h-full pb-16">
                <DetailHero
                    backdropSrc={details.backgroundUrl || details.posterUrl}
                    transitionKey={details.externalId}
                    posterSrc={details.posterUrl}
                    eyebrow={[details.type === 'TvShow' ? 'TV Series' : 'Movie', details.year].filter(Boolean).join(' · ')}
                    title={details.title}
                    chips={(
                        <>
                            {runtimeLabel && <HeroChip>{runtimeLabel}</HeroChip>}
                            {details.contentRating && <HeroChip>{details.contentRating}</HeroChip>}
                            {details.inLibrary && <HeroChip tone="accent">In your library</HeroChip>}
                            {details.nextAirDate && <HeroChip>Next air date {formatDate(details.nextAirDate)}</HeroChip>}
                            {requestStatus === 'Pending' && <HeroChip>Request pending</HeroChip>}
                            {(requestStatus === 'Approved' || requestStatus === 'Processing') && <HeroChip>Requested</HeroChip>}
                            {requestStatus === 'Available' && <HeroChip tone="accent">Available in library</HeroChip>}
                        </>
                    )}
                    ratings={details.rating != null && details.rating > 0
                        ? <RatingBadge value={details.rating} name="TMDB" />
                        : undefined}
                    credits={<HeroCredits directors={directorsFrom(details.cast)} genres={details.genres} studios={details.studios} />}
                    actions={(
                        <Button variant={inWatchlist ? 'secondary' : 'primary'} size="lg"
                            type="button"
                            onClick={handleToggleWatchlist}
                        >
                            {inWatchlist ? (
                                <>
                                    <BookmarkIcon filled />
                                    In Watchlist
                                </>
                            ) : (
                                <>
                                    <BookmarkIcon />
                                    Add to Watchlist
                                </>
                            )}
                        </Button>
                    )}
                    overview={details.overview}
                />

                <div className="px-12 max-md:px-4 pb-16">
                    <div className="mt-8">
                        <CastRow
                            cast={details.cast.map((actor, idx) => {
                                const isCrew = actor.role === 'Director' || actor.role === 'Writer' || actor.role === 'Creator' || actor.role === 'Crew';
                                return {
                                    id: actor.externalId,
                                    name: actor.name,
                                    role: isCrew ? actor.role : 'Actor',
                                    characterName: isCrew ? null : actor.role,
                                    profileImageUrl: actor.profileImageUrl,
                                    order: idx,
                                };
                            })}
                            onSelect={member => navigate(serverId ? `/server/${serverId}/discovery/${details.providerId}/actor/${member.id}` : `/discovery/${details.providerId}/actor/${member.id}`)}
                        />
                    </div>

                    {details.trailers.length > 0 && (
                        <div className="mt-16">
                            <MediaRow title="Trailers" variant="section">
                                {details.trailers.map((trailer, idx) => {
                                    const videoId = trailer.url.split('v=')[1]?.split('&')[0];
                                    if (!videoId) return null;
                                    return (
                                        <MediaRowItem key={idx}>
                                            <VideoCard
                                                title={trailer.name}
                                                imageUrl={`https://img.youtube.com/vi/${videoId}/hqdefault.jpg`}
                                                onClick={() => setPlayingTrailer(trailer)}
                                            />
                                        </MediaRowItem>
                                    );
                                })}
                            </MediaRow>
                        </div>
                    )}

                    {details.type === 'Movie' && autoLoad !== null && (
                        <div className="mt-16">
                            <h2 className="text-2xl font-bold mb-6 text-[var(--vora-text-primary)] border-b border-[var(--vora-border-subtle)] pb-2">Local Showtimes</h2>

                            {autoLoad === false && !showtimesFetched && !isLoadingTheaters ? (
                                <Button variant="secondary" size="md"
                                    onClick={fetchTheaters}
                                >
                                    <svg className="w-5 h-5 text-[var(--vora-accent-500)]" fill="none" stroke="currentColor" viewBox="0 0 24 24"><path strokeLinecap="round" strokeLinejoin="round" strokeWidth={2} d="M15 10l4.553-2.276A1 1 0 0121 8.618v6.764a1 1 0 01-1.447.894L15 14M5 18h8a2 2 0 002-2V8a2 2 0 00-2-2H5a2 2 0 00-2 2v8a2 2 0 002 2z" /></svg>
                                    Find Local Showtimes
                                </Button>
                            ) : isLoadingTheaters ? (
                                <div className="text-[var(--vora-text-muted)] flex items-center gap-3">
                                    <div className="w-5 h-5 border-2 border-[var(--vora-accent-500)] border-t-transparent rounded-full animate-spin"></div>
                                    Searching local theaters...
                                </div>
                            ) : theaters.length > 0 ? (
                                <div className="grid grid-cols-1 md:grid-cols-2 xl:grid-cols-3 gap-6">
                                    {theaters.map((theater, idx) => (
                                        <div key={idx} className="bg-[var(--vora-bg-sunken)]/50 border border-[var(--vora-border-subtle)] rounded-lg p-5">
                                            <h3 className="font-bold text-lg text-[var(--vora-text-primary)] mb-1">{theater.name}</h3>
                                            <p className="text-sm text-[var(--vora-text-muted)] mb-4">{theater.address}</p>
                                            <div className="flex flex-wrap gap-2">
                                                {theater.showtimes.map((st, i) => {
                                                    const status = getShowtimeStatus(st.time);

                                                    let containerClass = "px-3 py-1.5 border rounded flex flex-col items-center transition-colors ";
                                                    let timeClass = "font-bold ";
                                                    let formatClass = "text-[10px] uppercase tracking-wider ";

                                                    if (status === 'past') {
                                                        containerClass += "bg-[var(--vora-bg-raised)] border-[var(--vora-border-subtle)] opacity-50 grayscale";
                                                        timeClass += "text-[var(--vora-text-muted)] line-through";
                                                        formatClass += "text-[var(--vora-text-muted)]";
                                                    } else if (status === 'soon') {
                                                        containerClass += "bg-[var(--vora-warning-soft)] border-[color-mix(in_srgb,var(--vora-warning-500)_50%,transparent)]";
                                                        timeClass += "text-[var(--vora-warning-text)]";
                                                        formatClass += "text-[var(--vora-warning-500)]";
                                                    } else {
                                                        containerClass += "bg-[var(--vora-bg-raised)] border-[var(--vora-border-subtle)]";
                                                        timeClass += "text-[var(--vora-text-secondary)]";
                                                        formatClass += "text-[var(--vora-accent-500)]";
                                                    }

                                                    return (
                                                        <div key={i} className={containerClass}>
                                                            <span className={timeClass}>{st.time}</span>
                                                            <span className={formatClass}>{st.format}</span>
                                                        </div>
                                                    );
                                                })}
                                            </div>
                                        </div>
                                    ))}
                                </div>
                            ) : showtimesFetched ? (
                                <div className="text-[var(--vora-text-muted)] bg-[var(--vora-bg-sunken)]/30 p-4 rounded-lg inline-block border border-[var(--vora-border-subtle)]">
                                    No local showtimes found for this location.
                                </div>
                            ) : null}
                        </div>
                    )}
                </div>
            </div>

            <TrailerOverlay
                trailer={playingTrailer ? { name: playingTrailer.name, url: playingTrailer.url } : null}
                onClose={() => setPlayingTrailer(null)}
            />
            {toast}
        </>
    );
}