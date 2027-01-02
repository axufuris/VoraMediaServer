import { personPath, videoCountLabel } from '../People/people';
import { useState, useEffect, useRef } from 'react';
import { useNavigate, useParams } from 'react-router-dom';
import { searchService, type AggregatedGlobalSearchResponse } from '../../api/Discovery/searchService';
import { discoveryService, type DiscoveryItem } from '../../api/Discovery/discoveryService';
import { useFeatureFlags } from '../../hooks/useFeatureFlags';
import { storeMusicNav } from '../../pages/Client/Audio/Music/storeMusicNav';
import { formatDate, parseServerDate, yearOf } from '../../utils/serverTime';
import type { TaggedLiveTvSearchResult } from '../../api/Discovery/searchService';
import { useLiveTvSearchActions } from '../Search/useLiveTvSearchActions';
import { liveTvResultKey, liveTvSubtitle, liveTvTitle } from '../../utils/liveTvSearchLabels';
import { secureImageUrl } from '../../utils/secureImageUrl';
import { isEbook } from '../../utils/bookProgress';
import { bookPersonPath } from '../../utils/bookSearchLabels';
import IconButton from '../Client/Primitives/IconButton';

const NO_LIVE_TV: TaggedLiveTvSearchResult[] = [];

const searchHint = (libraryTypes: string[], liveTv: boolean): string => {
    const kinds = [
        'movies',
        'shows',
        (libraryTypes.includes('EBook') || libraryTypes.includes('Audiobook')) && 'books',
        libraryTypes.includes('Comic') && 'comics',
        'actors',
        liveTv && 'channels',
    ];
    return `Search ${kinds.filter(Boolean).join(', ')}...`;
};

export default function SearchBar({ libraryTypes = [] }: { libraryTypes?: string[] }) {
    const { serverId } = useParams<{ serverId?: string }>();
    const navigate = useNavigate();
    const { discover, liveTv: liveTvOn } = useFeatureFlags();
    const [query, setQuery] = useState('');
    const [localResults, setLocalResults] = useState<AggregatedGlobalSearchResponse | null>(null);
    const [discoveryResults, setDiscoveryResults] = useState<DiscoveryItem[]>([]);

    const [searchFailed, setSearchFailed] = useState(false);
    const [isLoading, setIsLoading] = useState(false);
    const [isOpen, setIsOpen] = useState(false);
    const dropdownRef = useRef<HTMLDivElement>(null);
    const liveTv = useLiveTvSearchActions(localResults?.liveTv ?? NO_LIVE_TV);

    const changeQuery = (value: string) => {
        setQuery(value);
        if (value.trim().length < 3) {
            setLocalResults(null);
            setDiscoveryResults([]);
            setSearchFailed(false);
            setIsLoading(false);
            setIsOpen(false);
        }
    };

    useEffect(() => {
        if (query.trim().length < 3) return;

        // Each part of a search stands on its own: a server with Discover
        // switched off refuses the Discover half, and that must not take the
        // library's results down with it. An answer to an earlier keystroke
        // that arrives late is dropped rather than shown over a newer one.
        let superseded = false;
        const timer = setTimeout(async () => {
            setIsLoading(true);
            const [local, discovery] = await Promise.allSettled([
                searchService.searchAllServers(query),
                discover ? discoveryService.search(query, serverId) : Promise.resolve<DiscoveryItem[]>([]),
            ]);
            if (superseded) return;

            if (local.status === 'rejected') console.error('Search failed', local.reason);
            if (discovery.status === 'rejected') console.error('Discovery search failed', discovery.reason);

            const localData = local.status === 'fulfilled' ? local.value : null;
            const discData = discovery.status === 'fulfilled' ? discovery.value : [];
            const localTitles = new Set([
                ...(localData?.movies ?? []).map(m => m.title.toLowerCase()),
                ...(localData?.tvShows ?? []).map(s => s.title.toLowerCase())
            ]);

            setLocalResults(localData);
            setSearchFailed(local.status === 'rejected');
            setDiscoveryResults(discData.filter(d => !localTitles.has(d.title.toLowerCase())));
            setIsOpen(true);
            setIsLoading(false);
        }, 400);

        return () => {
            superseded = true;
            clearTimeout(timer);
        };
    }, [query, serverId, discover]);

    useEffect(() => {
        const handleClickOutside = (event: MouseEvent) => {
            if (dropdownRef.current && !dropdownRef.current.contains(event.target as Node)) {
                setIsOpen(false);
            }
        };
        document.addEventListener('mousedown', handleClickOutside);
        return () => document.removeEventListener('mousedown', handleClickOutside);
    }, []);

    const handleViewMore = () => {
        setIsOpen(false);
        navigate(`/search?q=${encodeURIComponent(query)}`);
    };

    const handleItemClick = (path: string) => {
        changeQuery('');
        navigate(path);
    };

    const formatReleaseDisplay = (releaseDate?: string, fallbackYear?: number | null) => {
        if (!releaseDate) return fallbackYear ? fallbackYear.toString() : 'Unknown';
        const date = parseServerDate(releaseDate);
        if (!date) return fallbackYear ? fallbackYear.toString() : 'Unknown';
        if (date > new Date()) {
            return formatDate(releaseDate, { year: 'numeric', month: 'short', day: 'numeric' });
        }
        return String(yearOf(releaseDate) ?? date.getFullYear());
    };

    const totalLocalResults = localResults ?
        localResults.movies.length + localResults.tvShows.length + localResults.actors.length + localResults.collections.length + (localResults.music?.length ?? 0) + localResults.liveTv.length + localResults.books.length + localResults.audiobooks.length + localResults.comics.length + localResults.bookPeople.length + localResults.videoPeople.length
        : 0;

    const showServerLabels = (localResults?.serverCount ?? 0) > 1;
    const failedServerCount = localResults?.failedServerIds.length ?? 0;
    const appendServer = (base: string, serverName: string): string =>
        showServerLabels ? `${base} • ${serverName}` : base;

    const navigateToMusic = (targetServerId: string, artistId?: string, albumId?: string) => {
        storeMusicNav(albumId ? { view: 'album', albumId, artistId } : { view: 'artist', artistId });
        handleItemClick(`/server/${targetServerId}/music`);
    };

    const totalResults = totalLocalResults + discoveryResults.length;

    const openLiveTv = (result: TaggedLiveTvSearchResult) => {
        changeQuery('');
        if (result.isLive) liveTv.play(result);
        else liveTv.open(result);
    };

    return (
        <div className="pointer-events-auto relative w-full max-w-xl" ref={dropdownRef}>
            <div className="relative flex items-center">
                <svg
                    className="absolute left-3 z-10 h-5 w-5"
                    fill="none"
                    stroke="currentColor"
                    viewBox="0 0 24 24"
                    style={{ color: 'var(--vora-text-muted)' }}
                >
                    <path strokeLinecap="round" strokeLinejoin="round" strokeWidth={2} d="M21 21l-6-6m2-5a7 7 0 11-14 0 7 7 0 0114 0z" />
                </svg>
                <input
                    type="text"
                    className="vora-float w-full rounded-full py-2 pl-10 pr-10 transition-[border-color,box-shadow] focus:outline-none"
                    style={{
                        color: 'var(--vora-text-primary)',
                    }}
                    placeholder={searchHint(libraryTypes, liveTvOn)}
                    value={query}
                    onChange={(e) => changeQuery(e.target.value)}
                    onFocus={(e) => {
                        e.currentTarget.style.borderColor = 'var(--vora-accent-500)';
                        e.currentTarget.style.boxShadow = '0 0 0 3px var(--vora-accent-focus-ring)';
                        if (query.trim().length >= 3) setIsOpen(true);
                    }}
                    onBlur={(e) => {
                        e.currentTarget.style.borderColor = '';
                        e.currentTarget.style.boxShadow = '';
                    }}
                />
                {query && (
                    <IconButton
                        type="button"
                        onClick={() => changeQuery('')}
                        aria-label="Clear search" className="absolute right-3"
                        style={{ color: 'var(--vora-text-muted)' }}
                    >
                        <svg className="h-5 w-5" fill="none" stroke="currentColor" viewBox="0 0 24 24">
                            <path strokeLinecap="round" strokeLinejoin="round" strokeWidth={2} d="M6 18L18 6M6 6l12 12" />
                        </svg>
                    </IconButton>
                )}
            </div>

            {isOpen && query.length >= 3 && (
                <div
                    className="vora-panel shadow-[var(--vora-shadow-overlay)] absolute left-0 right-0 top-full z-50 mt-2 overflow-hidden rounded-xl max-md:fixed max-md:inset-x-2 max-md:top-16 max-md:mt-0"
                >
                    <div
                        className="flex items-center justify-between p-3"
                        style={{ borderBottom: '1px solid var(--vora-border-subtle)', background: 'color-mix(in srgb, var(--vora-bg-canvas) 50%, transparent)' }}
                    >
                        <h3 className="m-0 text-sm font-semibold" style={{ color: 'var(--vora-text-secondary)' }}>Top results for "{query}"</h3>
                        {isLoading && <div className="h-4 w-4 animate-spin rounded-full border-2 border-current border-t-transparent" style={{ color: 'var(--vora-accent-500)' }} />}
                    </div>

                    {failedServerCount > 0 && (
                        <div
                            className="px-3 py-2 text-xs"
                            style={{
                                background: 'var(--vora-warning-soft)',
                                borderBottom: '1px solid color-mix(in srgb, var(--vora-warning-500) 35%, transparent)',
                                color: 'var(--vora-warning-text)',
                            }}
                        >
                            Couldn't reach {failedServerCount} server{failedServerCount === 1 ? '' : 's'} — showing partial results.
                        </div>
                    )}

                    <div className="max-h-[60vh] overflow-y-auto">
                        {totalResults === 0 && !isLoading ? (
                            <div className="p-4 text-center text-sm" style={{ color: 'var(--vora-text-muted)' }}>{searchFailed ? "Couldn't search right now. Try again in a moment." : 'No results found.'}</div>
                        ) : (
                            <ul className="py-1">
                                {localResults?.movies.slice(0, 3).map(m => (
                                    <DropdownItem key={`m-${m.serverId}-${m.id}`} title={m.title} subtitle={appendServer(`${formatReleaseDisplay(m.releaseDate)} • Movie`, m.serverName)} imageUrl={m.posterUrl} onClick={() => handleItemClick(`/server/${m.serverId}/media/${m.id}`)} />
                                ))}
                                {localResults?.tvShows.slice(0, 3).map(s => (
                                    <DropdownItem key={`s-${s.serverId}-${s.id}`} title={s.title} subtitle={appendServer('Show', s.serverName)} imageUrl={s.posterUrl} onClick={() => handleItemClick(`/server/${s.serverId}/media/${s.id}`)} />
                                ))}
                                {[...(localResults?.books.slice(0, 3) ?? []), ...(localResults?.audiobooks.slice(0, 3) ?? [])].map(book => (
                                    <DropdownItem
                                        key={`book-${book.serverId}-${book.id}`}
                                        title={book.title}
                                        subtitle={appendServer([isEbook(book) ? 'Book' : 'Audiobook', book.authors].filter(Boolean).join(' • '), book.serverName)}
                                        imageUrl={book.coverUrl}
                                        isSquare={!isEbook(book)}
                                        onClick={() => handleItemClick(`/server/${book.serverId}/book/${book.id}`)}
                                    />
                                ))}
                                {localResults?.comics.slice(0, 3).map(comic => (
                                    <DropdownItem
                                        key={`comic-${comic.serverId}-${comic.id}`}
                                        title={comic.title}
                                        subtitle={appendServer(comic.kind === 'Series' ? 'Comic series' : 'Comic', comic.serverName)}
                                        imageUrl={comic.coverUrl}
                                        onClick={() => handleItemClick(`/server/${comic.serverId}/${comic.kind === 'Series' ? 'comic-series' : 'comic'}/${comic.id}`)}
                                    />
                                ))}
                                {localResults?.collections.slice(0, 3).map(c => (
                                    <DropdownItem key={`c-${c.serverId}-${c.id}`} title={c.title} subtitle={appendServer('Collection', c.serverName)} imageUrl={c.posterUrl} onClick={() => handleItemClick(`/server/${c.serverId}/collection/${c.id}`)} />
                                ))}
                                {localResults?.music?.slice(0, 3).map(m => (
                                    <DropdownItem
                                        key={`music-${m.serverId}-${m.type}-${m.id}`}
                                        title={m.title}
                                        subtitle={appendServer(m.subtitle ? `${m.type} • ${m.subtitle}` : m.type, m.serverName)}
                                        imageUrl={m.artworkUrl}
                                        isRound={m.type === 'Artist'}
                                        onClick={() => navigateToMusic(m.serverId, m.artistId, m.albumId)}
                                    />
                                ))}

                                {localResults?.liveTv.slice(0, 3).map(r => (
                                    <DropdownItem
                                        key={`tv-${liveTvResultKey(r)}`}
                                        title={liveTvTitle(r)}
                                        subtitle={appendServer(liveTvSubtitle(r), r.serverName)}
                                        imageUrl={secureImageUrl(r.channel.logoUrl)}
                                        isLogo
                                        onClick={() => openLiveTv(r)}
                                    />
                                ))}

                                {localResults?.actors.slice(0, 3).map(a => (
                                    <DropdownItem key={`a-${a.serverId}-${a.id}`} title={a.name} subtitle={appendServer('Actor', a.serverName)} imageUrl={a.profileImageUrl} isRound onClick={() => handleItemClick(`/server/${a.serverId}/actor/${a.id}`)} />
                                ))}
                                {localResults?.videoPeople.slice(0, 3).map(person => (
                                    <DropdownItem key={`vp-${person.serverId}-${person.id}`} title={person.name} subtitle={appendServer(videoCountLabel(person.videoCount), person.serverName)} imageUrl={person.photoUrl ?? undefined} isRound onClick={() => handleItemClick(personPath(person.id, person.serverId))} />
                                ))}
                                {localResults?.bookPeople.slice(0, 3).map(person => (
                                    <DropdownItem key={`bp-${person.serverId}-${person.id}`} title={person.name} subtitle={appendServer(person.roles.join(', '), person.serverName)} imageUrl={person.imageUrl} isRound onClick={() => handleItemClick(bookPersonPath(person))} />
                                ))}

                                {discoveryResults.length > 0 && (
                                    <>
                                        {totalLocalResults > 0 && <div className="mx-4 my-2" style={{ borderTop: '1px solid var(--vora-border-subtle)' }} />}
                                        <div
                                            className="flex items-center gap-2 px-4 py-1.5 text-xs font-bold uppercase tracking-widest"
                                            style={{ background: 'color-mix(in srgb, var(--vora-bg-surface) 50%, transparent)', color: 'var(--vora-text-muted)' }}
                                        >
                                            <svg className="h-4 w-4" fill="none" stroke="currentColor" viewBox="0 0 24 24" style={{ color: 'var(--vora-accent-500)' }}>
                                                <circle cx="12" cy="12" r="9" />
                                                <path d="m15 9-2 6-6 2 2-6 6-2z" />
                                            </svg>
                                            Discovery
                                        </div>
                                        {discoveryResults.map(d => (
                                            <DropdownItem
                                                key={`disc-${d.externalId}`}
                                                title={d.title}
                                                subtitle={`${formatReleaseDisplay(d.releaseDate, d.year)} • ${d.type === 'TvShow' ? 'Show' : 'Movie'} • Not in Library`}
                                                imageUrl={d.posterUrl}
                                                onClick={() => handleItemClick(serverId ? `/server/${serverId}/discovery/${d.providerId}/${d.type}/${d.externalId}` : `/discovery/${d.providerId}/${d.type}/${d.externalId}`)}
                                            />
                                        ))}
                                    </>
                                )}
                            </ul>
                        )}
                    </div>

                    {totalLocalResults > 0 && (
                        <div
                            className="p-3"
                            style={{ background: 'color-mix(in srgb, var(--vora-bg-canvas) 70%, transparent)', borderTop: '1px solid var(--vora-border-subtle)' }}
                        >
                            <button
                                type="button"
                                onClick={handleViewMore}
                                className="w-full cursor-pointer rounded-md py-2 text-sm font-semibold transition-colors"
                                style={{ background: 'var(--vora-accent-soft)', color: 'var(--vora-accent-text)', border: '1px solid var(--vora-accent-soft-hover)' }}
                            >
                                View more results
                            </button>
                        </div>
                    )}
                </div>
            )}
            {liveTv.modal}
        </div>
    );
}

function DropdownItem({ title, subtitle, imageUrl, isRound, isSquare, isLogo, onClick }: { title: string, subtitle: string, imageUrl?: string | null, isRound?: boolean, isSquare?: boolean, isLogo?: boolean, onClick: () => void }) {
    return (
        <li
            onClick={onClick}
            className="flex cursor-pointer items-center gap-3 px-4 py-2 vora-row-interactive"
        >
            <div
                className={`flex shrink-0 items-center justify-center overflow-hidden ${isRound ? 'h-12 w-12 rounded-full' : isLogo ? 'h-10 w-14 rounded' : isSquare ? 'h-10 w-10 rounded' : 'h-14 w-10 rounded'}`}
                style={{ background: 'var(--vora-bg-sunken)', border: isRound ? 'none' : '1px solid var(--vora-border-subtle)' }}
            >
                {imageUrl ? (
                    <img src={imageUrl} alt={title} className={`h-full w-full ${isLogo ? 'object-contain p-1' : 'object-cover'}`} />
                ) : (
                    <svg className="h-6 w-6" fill="currentColor" viewBox="0 0 20 20" style={{ color: 'var(--vora-text-disabled)' }}>
                        <path fillRule="evenodd" d="M4 3a2 2 0 00-2 2v10a2 2 0 002 2h12a2 2 0 002-2V5a2 2 0 00-2-2H4zm12 12H4l4-8 3 6 2-4 3 6z" clipRule="evenodd" />
                    </svg>
                )}
            </div>
            <div className="flex flex-col overflow-hidden">
                <span className="truncate text-sm font-medium" style={{ color: 'var(--vora-text-primary)' }}>{title}</span>
                <span className="truncate text-xs" style={{ color: 'var(--vora-text-muted)' }}>{subtitle}</span>
            </div>
        </li>
    );
}
