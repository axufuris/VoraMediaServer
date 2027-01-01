import { useEffect, useState, type FormEvent } from 'react';
import { discoveryService, type DiscoveryItem } from '../../api/Discovery/discoveryService';
import type { ReadingType } from '../../api/Discovery/readingRequestService';
import { resolveReason } from '../../utils/apiError';
import { watchlistKey } from '../../utils/watchlistKey';
import Button from '../Client/Primitives/Button';
import EmptyState from '../Client/Primitives/EmptyState';
import { TextField } from '../Client/Primitives/Field';
import MediaGrid from '../Client/Primitives/MediaGrid';
import DiscoveryCard from './DiscoveryCard';

interface ReadingSearchProps {
    type: ReadingType;
    query: string;
    serverId?: string;
    watchlistIds: Set<string>;
    onSearch: (query: string) => void;
}

interface Found {
    key: string;
    items: DiscoveryItem[];
    problem?: string;
}

const PLACEHOLDERS: Record<ReadingType, string> = {
    EBook: 'Title or author',
    Audiobook: 'Title or author',
    Comic: 'Series title',
};

/** The search box at the top of a Books, Audiobooks or Comics tab, and what it found. */
export default function ReadingSearch({ type, query, serverId, watchlistIds, onSearch }: ReadingSearchProps) {
    const [found, setFound] = useState<Found | null>(null);
    const key = `${serverId ?? ''}|${type}|${query}`;
    const isLongEnough = query.length >= 3;

    useEffect(() => {
        if (!isLongEnough) return;
        let cancelled = false;
        discoveryService.searchReading(type, query, serverId)
            .then(items => { if (!cancelled) setFound({ key, items }); })
            .catch(error => { if (!cancelled) setFound({ key, items: [], problem: resolveReason(error) ?? 'Try again in a moment.' }); });
        return () => { cancelled = true; };
    }, [type, query, serverId, key, isLongEnough]);

    const submit = (event: FormEvent<HTMLFormElement>) => {
        event.preventDefault();
        onSearch(String(new FormData(event.currentTarget).get('q') ?? '').trim());
    };

    const shown = found?.key === key ? found : null;

    return (
        <div className="px-8 max-md:px-4">
            <form key={`${type}|${query}`} onSubmit={submit} className="flex max-w-2xl gap-3">
                <TextField name="q" type="search" defaultValue={query} aria-label={PLACEHOLDERS[type]} placeholder={PLACEHOLDERS[type]} className="min-w-0 flex-1" />
                <Button type="submit" variant="primary">Search</Button>
                {query && <Button type="button" variant="secondary" onClick={() => onSearch('')}>Clear</Button>}
            </form>
            {query && (
                <div className="mt-8">
                    {!isLongEnough ? (
                        <p role="status" className="m-0 text-sm" style={{ color: 'var(--vora-text-muted)' }}>Type at least 3 characters.</p>
                    ) : !shown ? (
                        <p role="status" className="m-0 text-sm" style={{ color: 'var(--vora-text-muted)' }}>Searching…</p>
                    ) : shown.items.length === 0 ? (
                        <EmptyState title={shown.problem ? 'The search didn’t work' : 'Nothing found'} description={shown.problem ?? 'Try fewer words, or the author’s name.'} />
                    ) : (
                        <MediaGrid>
                            {shown.items.map(item => (
                                <DiscoveryCard key={`${item.providerId}-${item.externalId}`} item={item} serverId={serverId} onWatchlist={watchlistIds.has(watchlistKey(item.providerId, item.externalId))} fill />
                            ))}
                        </MediaGrid>
                    )}
                </div>
            )}
        </div>
    );
}
