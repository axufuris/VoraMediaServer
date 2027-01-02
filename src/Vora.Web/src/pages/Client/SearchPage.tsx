import { useEffect, useState } from 'react';
import { useSearchParams, useNavigate, useParams } from 'react-router-dom';
import { searchService, type AggregatedGlobalSearchResponse } from '../../api/Discovery/searchService';
import { discoveryService, type DiscoveryItem } from '../../api/Discovery/discoveryService';
import { useFeatureFlags } from '../../hooks/useFeatureFlags';
import { storeMusicNav } from './Audio/Music/storeMusicNav';
import MediaCard from '../../components/Client/Primitives/MediaCard';
import PersonCard from '../../components/Client/Primitives/PersonCard';
import { personPath, videoCountLabel } from '../../components/People/people';
import MediaGrid from '../../components/Client/Primitives/MediaGrid';
import PageHeader from '../../components/Client/Primitives/PageHeader';
import EmptyState from '../../components/Client/Primitives/EmptyState';
import { formatDate, parseServerDate, yearOf } from '../../utils/serverTime';
import BookSearchResult from '../../components/Books/BookSearchResult';
import ComicSearchResult from '../../components/Comics/ComicSearchResult';
import { bookPersonPath } from '../../utils/bookSearchLabels';
import LiveTvSearchList from '../../components/Search/LiveTvSearchList';
import ReadingSearchRows from '../../components/Discovery/ReadingSearchRows';
import { useLiveTvSearchActions } from '../../components/Search/useLiveTvSearchActions';

const NO_LIVE_TV: AggregatedGlobalSearchResponse['liveTv'] = [];

export default function SearchPage() {
    const { serverId } = useParams<{ serverId?: string }>();
    const [searchParams] = useSearchParams();
    const query = searchParams.get('q') || '';
    const navigate = useNavigate();
    const { discover } = useFeatureFlags();

    const [results, setResults] = useState<AggregatedGlobalSearchResponse | null>(null);
    const [discoveryResults, setDiscoveryResults] = useState<DiscoveryItem[]>([]);
    const [foundReading, setFoundReading] = useState(false);
    const [isLoading, setIsLoading] = useState(false);
    const liveTv = useLiveTvSearchActions(results?.liveTv ?? NO_LIVE_TV);

    useEffect(() => {
        if (!query || query.length < 3) return;

        const fetchResults = async () => {
            setIsLoading(true);
            try {
                const [local, discovery] = await Promise.allSettled([
                    searchService.searchAllServers(query),
                    discover ? discoveryService.search(query, serverId) : Promise.resolve<DiscoveryItem[]>([])
                ]);

                if (local.status === 'rejected') {
                    console.error('Local search failed', local.reason);
                }
                const localData = local.status === 'fulfilled' ? local.value : null;
                setResults(localData);

                if (discovery.status === 'rejected') {
                    console.error('Discovery search failed', discovery.reason);
                    setDiscoveryResults([]);
                } else {
                    // The server marks what the library already has by its
                    // TMDB id; matching titles also hid a remake or a namesake
                    // the library doesn't have.
                    setDiscoveryResults(discovery.value.filter(d => !d.inLibrary));
                }
            } finally {
                setIsLoading(false);
            }
        };

        fetchResults();
    }, [query, serverId, discover]);

    const formatReleaseDisplay = (releaseDate?: string, fallbackYear?: number | null) => {
        if (!releaseDate) return fallbackYear ? fallbackYear.toString() : null;
        const date = parseServerDate(releaseDate);
        if (!date) return fallbackYear ? fallbackYear.toString() : null;
        if (date > new Date()) {
            return formatDate(releaseDate, { year: 'numeric', month: 'short', day: 'numeric' });
        }
        return String(yearOf(releaseDate) ?? date.getFullYear());
    };

    if (isLoading) {
        return (
            <div className="flex min-h-full items-center justify-center pb-16">
                <div className="h-12 w-12 animate-spin rounded-full border-2 border-current border-t-transparent" style={{ color: 'var(--vora-accent-500)' }} />
            </div>
        );
    }

    if (!results) {
        return (
            <div className="min-h-full pb-16">
                <PageHeader title="Search" subtitle="Type at least 3 characters to search across all libraries." />
                <EmptyState
                    title="What are you looking for?"
                    description="Try a title, an actor, or a collection name."
                    icon={(
                        <svg width="40" height="40" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.5">
                            <circle cx="11" cy="11" r="8" />
                            <path d="m21 21-4.3-4.3" />
                        </svg>
                    )}
                />
            </div>
        );
    }

    const showServerLabels = results.serverCount > 1;
    const failedServerCount = results.failedServerIds.length;

    const navigateToMedia = (targetServerId: string, id: string) => {
        navigate(`/server/${targetServerId}/media/${id}`);
    };

    const navigateToActor = (targetServerId: string, id: string) => {
        navigate(`/server/${targetServerId}/actor/${id}`);
    };

    const navigateToCollection = (targetServerId: string, id: string) => {
        navigate(`/server/${targetServerId}/collection/${id}`);
    };

    const handleMusicNavigate = (targetServerId: string, artistId?: string, albumId?: string) => {
        storeMusicNav(albumId ? { view: 'album', albumId, artistId } : { view: 'artist', artistId });
        navigate(`/server/${targetServerId}/music`);
    };

    const navigateToDiscovery = (providerId: string, type: string, externalId: string) => {
        const basePath = serverId ? `/server/${serverId}` : '';
        navigate(`${basePath}/discovery/${providerId}/${type}/${externalId}`);
    };

    const bookShelves = [{ title: 'Books', books: results.books }, { title: 'Audiobooks', books: results.audiobooks }];
    const refresh = () => {
        searchService.searchAllServers(query).then(setResults).catch(error => console.error('Could not search again', error));
    };

    const hasResults = results.books.length > 0 || results.audiobooks.length > 0 || results.comics.length > 0 || results.bookPeople.length > 0 || results.videoPeople.length > 0 || results.movies.length > 0 || results.tvShows.length > 0 || results.actors.length > 0 || results.collections.length > 0 || (results.music?.length ?? 0) > 0 || results.liveTv.length > 0 || discoveryResults.length > 0 || foundReading;

    return (
        <div className="min-h-full pb-16">
            <PageHeader title={`Search results for "${query}"`} subtitle={hasResults ? 'Tap any result to open it.' : undefined} />

            <div className="px-8 max-md:px-4">
                {failedServerCount > 0 && (
                    <div
                        className="mb-6 rounded-md px-3 py-2 text-xs font-medium"
                        style={{ background: 'var(--vora-warning-soft)', border: '1px solid color-mix(in srgb, var(--vora-warning-500) 35%, transparent)', color: 'var(--vora-warning-text)' }}
                    >
                        Couldn't reach {failedServerCount} server{failedServerCount === 1 ? '' : 's'} — showing partial results.
                    </div>
                )}

                {!hasResults && (
                    <EmptyState
                        title="No results"
                        description="Nothing matched your query. Try a different spelling or shorter term."
                    />
                )}

                <div className="space-y-10">
                {results.movies.length > 0 && (
                    <MediaGrid title="Movies">
                            {results.movies.map(m => {
                                const release = formatReleaseDisplay(m.releaseDate);
                                const subtitle = showServerLabels
                                    ? (release ? `${release} • ${m.serverName}` : m.serverName)
                                    : release;
                                return (
                                    <MediaCard
                                        key={`${m.serverId}-${m.id}`}
                                        title={m.title}
                                        captionLines={subtitle ? [subtitle] : []}
                                        imageUrl={m.posterUrl}
                                        onClick={() => navigateToMedia(m.serverId, m.id)}
                                        menu={{ id: m.id, serverId: m.serverId }}
                                        fill
                                    />
                                );
                            })}
                    </MediaGrid>
                )}

                {results.tvShows.length > 0 && (
                    <MediaGrid title="TV Shows">
                            {results.tvShows.map(m => {
                                const release = formatReleaseDisplay(m.releaseDate);
                                const subtitle = showServerLabels
                                    ? (release ? `${release} • ${m.serverName}` : m.serverName)
                                    : release;
                                return (
                                    <MediaCard
                                        key={`${m.serverId}-${m.id}`}
                                        title={m.title}
                                        captionLines={subtitle ? [subtitle] : []}
                                        imageUrl={m.posterUrl}
                                        onClick={() => navigateToMedia(m.serverId, m.id)}
                                        menu={{ id: m.id, serverId: m.serverId }}
                                        fill
                                    />
                                );
                            })}
                    </MediaGrid>
                )}

                {bookShelves.map(shelf => shelf.books.length > 0 && (
                    <MediaGrid key={shelf.title} title={shelf.title}>
                        {shelf.books.map(book => (
                            <BookSearchResult key={`${book.serverId}-${book.id}`} book={book} showServer={showServerLabels} onChanged={refresh} />
                        ))}
                    </MediaGrid>
                ))}

                {results.comics.length > 0 && (
                    <MediaGrid title="Comics">
                        {results.comics.map(comic => (
                            <ComicSearchResult key={`${comic.serverId}-${comic.id}`} comic={comic} showServer={showServerLabels} onChanged={refresh} />
                        ))}
                    </MediaGrid>
                )}

                {results.collections.length > 0 && (
                    <MediaGrid title="Collections">
                            {results.collections.map(c => (
                                <MediaCard
                                    key={`${c.serverId}-${c.id}`}
                                    title={c.title}
                                    captionLines={[showServerLabels ? `Collection • ${c.serverName}` : 'Collection']}
                                    imageUrl={c.posterUrl}
                                    onClick={() => navigateToCollection(c.serverId, c.id)}
                                    fill
                                />
                            ))}
                    </MediaGrid>
                )}

                {results.music && results.music.length > 0 && (
                    <MediaGrid title="Music">
                            {results.music.map(r => {
                                const baseSubtitle = `${r.type}${r.subtitle ? ` • ${r.subtitle}` : ''}`;
                                return (
                                    <MediaCard
                                        key={`${r.serverId}-${r.type}-${r.id}`}
                                        title={r.title}
                                        captionLines={[showServerLabels ? `${baseSubtitle} • ${r.serverName}` : baseSubtitle]}
                                        imageUrl={r.artworkUrl}
                                        shape={r.type === 'Artist' ? 'circle' : 'square'}
                                        onClick={() => handleMusicNavigate(r.serverId, r.artistId, r.albumId)}
                                        fill
                                    />
                                );
                            })}
                    </MediaGrid>
                )}

                {results.liveTv.length > 0 && (
                    <LiveTvSearchList results={results.liveTv} actions={liveTv} showServerLabels={showServerLabels} />
                )}

                {results.actors.length > 0 && (
                    <MediaGrid title="People">
                            {results.actors.map(a => (
                                <PersonCard
                                    key={`${a.serverId}-${a.id}`}
                                    name={a.name}
                                    role={showServerLabels ? a.serverName : undefined}
                                    imageUrl={a.profileImageUrl}
                                    onClick={() => navigateToActor(a.serverId, a.id)}
                                />
                            ))}
                    </MediaGrid>
                )}

                {results.videoPeople.length > 0 && (
                    <MediaGrid title="People in Your Videos">
                        {results.videoPeople.map(person => (
                            <PersonCard
                                key={`${person.serverId}-${person.id}`}
                                name={person.name}
                                role={showServerLabels ? person.serverName : undefined}
                                characterName={videoCountLabel(person.videoCount)}
                                imageUrl={person.photoUrl}
                                navId={`person|${person.id}`}
                                onClick={() => navigate(personPath(person.id, person.serverId))}
                            />
                        ))}
                    </MediaGrid>
                )}

                {results.bookPeople.length > 0 && (
                    <MediaGrid title="Authors & Creators">
                        {results.bookPeople.map(person => (
                            <PersonCard
                                key={`${person.serverId}-${person.id}`}
                                name={person.name}
                                role={[...person.roles, ...(showServerLabels ? [person.serverName] : [])].join(' • ')}
                                imageUrl={person.imageUrl}
                                onClick={() => navigate(bookPersonPath(person))}
                            />
                        ))}
                    </MediaGrid>
                )}

                {discoveryResults.length > 0 && (
                    <MediaGrid
                        title={(
                            <span className="inline-flex items-center gap-2" style={{ color: 'var(--vora-accent-text)' }}>
                                <svg width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.75"><circle cx="12" cy="12" r="9" /><path d="m15 9-2 6-6 2 2-6 6-2z" /></svg>
                                Discovery (not in library)
                            </span>
                        )}
                    >
                            {discoveryResults.map(d => {
                                const release = formatReleaseDisplay(d.releaseDate, d.year);
                                return (
                                    <MediaCard
                                        key={d.externalId}
                                        title={d.title}
                                        captionLines={release ? [release] : []}
                                        imageUrl={d.posterUrl}
                                        onClick={() => navigateToDiscovery(d.providerId, d.type, d.externalId)}
                                        fill
                                    />
                                );
                            })}
                    </MediaGrid>
                )}

                {discover && query.length >= 3 && <ReadingSearchRows query={query} serverId={serverId} onFound={setFoundReading} />}
                </div>
            </div>
            {liveTv.modal}
        </div>
    );
}
