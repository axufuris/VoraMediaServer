import { useNavigate } from 'react-router-dom';
import type { DiscoveryItem } from '../../api/Discovery/discoveryService';
import { discoveryTarget } from '../../utils/discoveryNavigation';
import { isReadingType } from '../../utils/readingType';
import MediaCard from '../Client/Primitives/MediaCard';
import { discoveryBadge } from './discoveryBadge';

interface DiscoveryCardProps {
    item: DiscoveryItem;
    serverId?: string;
    onWatchlist?: boolean;
    fill?: boolean;
}

/** One title in Discover: a film or show, or a book, audiobook or comic with its author under it. */
export default function DiscoveryCard({ item, serverId, onWatchlist = false, fill }: DiscoveryCardProps) {
    const navigate = useNavigate();
    const isReading = isReadingType(item.type);
    const author = item.authors?.map(known => known.name).join(', ');
    const lines = [isReading ? author : undefined, item.year ? String(item.year) : undefined];
    return (
        <MediaCard
            imageUrl={item.posterUrl}
            shape={item.type === 'Audiobook' ? 'square' : 'poster'}
            title={item.title}
            captionLines={lines.filter(line => !!line).map(String)}
            badge={discoveryBadge(item, onWatchlist)}
            onClick={() => navigate(discoveryTarget(item, serverId))}
            navId={item.externalId}
            fill={fill}
        />
    );
}
