import type { ComicSeriesItem } from '../../api/Comics/comicService';
import { useCardsInSteps } from '../../hooks/useCardsInSteps';
import { seriesFacts } from '../../utils/comicLabels';
import MediaCard from '../Client/Primitives/MediaCard';
import MediaGrid from '../Client/Primitives/MediaGrid';
import { useComicActions } from './useComicActions';
import { useOpenedMenu } from './useOpenedMenu';

interface ComicSeriesGridProps {
    series: ComicSeriesItem[];
    serverId?: string;
    onChanged: () => void;
}

export default function ComicSeriesGrid({ series, serverId, onChanged }: ComicSeriesGridProps) {
    const actions = useComicActions(serverId, onChanged);
    const { openMenu, menu } = useOpenedMenu();
    const shown = useCardsInSteps(series.length, 80);
    return (
        <>
            <MediaGrid size="sm">
                {series.slice(0, shown).map(entry => (
                    <MediaCard
                        key={entry.id}
                        title={entry.title}
                        captionLines={[seriesFacts(entry)]}
                        imageUrl={entry.coverUrl}
                        size="sm"
                        fill
                        unplayedCount={entry.unread}
                        isPlayed={entry.issues > 0 && entry.unread === 0}
                        navId={entry.id}
                        onClick={() => actions.openSeries(entry.id)}
                        onMenu={at => openMenu(entry.title, actions.seriesMenu(entry), at)}
                        onPlay={() => { void actions.readSeries(entry.id); }}
                        playLabel={`Read ${entry.title}`}
                    />
                ))}
            </MediaGrid>
            {menu}
        </>
    );
}
