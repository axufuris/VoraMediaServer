import type { PopularitySource } from '../../api/Music/musicService';
import PopularitySourceMark from './PopularitySourceMark';
import { popularitySourceName } from './popularitySource';
import { formatCompactCount } from '../../utils/compactCount';

interface PopularityCountProps {
    value?: number | null;
    // Where the figure came from, so the mark and tooltip name the right service.
    source?: PopularitySource | null;
    // What the number counts, for the tooltip and screen readers.
    unit: 'listeners' | 'plays';
    className?: string;
}

// A ListenBrainz or Last.fm figure: that service's mark and a compact number,
// with the full number on hover. Nothing at all when there is no figure.
export default function PopularityCount({ value, source, unit, className }: PopularityCountProps) {
    if (value == null) return null;
    return (
        <span
            className={`inline-flex items-center gap-1 tabular-nums ${className ?? ''}`}
            title={`${value.toLocaleString()} ${unit} on ${popularitySourceName(source)}`}
        >
            <PopularitySourceMark source={source} className="h-3 w-3" />
            <span>{formatCompactCount(value)}</span>
            <span className="sr-only">{unit}</span>
        </span>
    );
}
