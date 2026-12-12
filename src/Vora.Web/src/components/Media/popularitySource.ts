import type { PopularitySource } from '../../api/Music/musicService';

// A figure from a server older than the source field is always Last.fm's.
export function popularitySourceName(source?: PopularitySource | null): string {
    return source === 'ListenBrainz' ? 'ListenBrainz' : 'Last.fm';
}
