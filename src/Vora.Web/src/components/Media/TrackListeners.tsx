import type { PopularitySource } from '../../api/Music/musicService';
import PopularityCount from './PopularityCount';

interface TrackListenersProps {
    listeners?: number | null;
    source?: PopularitySource | null;
}

export default function TrackListeners({ listeners, source }: TrackListenersProps) {
    return (
        <div className="hidden sm:flex w-20 items-center justify-end text-xs text-[var(--vora-text-disabled)] shrink-0">
            <PopularityCount value={listeners} source={source} unit="listeners" />
        </div>
    );
}
