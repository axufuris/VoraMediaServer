import type { PopularitySource } from '../../api/Music/musicService';
import LastFmMark from './LastFmMark';
import ListenBrainzMark from './ListenBrainzMark';

export default function PopularitySourceMark({ source, className }: { source?: PopularitySource | null; className?: string }) {
    return source === 'ListenBrainz' ? <ListenBrainzMark className={className} /> : <LastFmMark className={className} />;
}
