import type { ComicSeriesItem } from '../../api/Comics/comicService';
import { useCardsInSteps } from '../../hooks/useCardsInSteps';
import MediaGrid from '../Client/Primitives/MediaGrid';
import ComicSeriesCard from './ComicSeriesCard';
import { useComicActions } from './useComicActions';
import { useComicSeriesMenu } from './useComicSeriesMenu';

interface ComicSeriesGridProps {
    series: ComicSeriesItem[];
    serverId?: string;
    onChanged: () => void;
}

export default function ComicSeriesGrid({ series, serverId, onChanged }: ComicSeriesGridProps) {
    const actions = useComicActions(serverId, onChanged);
    const { openMenu, menu } = useComicSeriesMenu(actions, serverId);
    const shown = useCardsInSteps(series.length, 80);
    return (
        <>
            <MediaGrid size="sm">
                {series.slice(0, shown).map(entry => (
                    <ComicSeriesCard key={entry.id} series={entry} actions={actions} onMenu={openMenu} fill />
                ))}
            </MediaGrid>
            {menu}
        </>
    );
}
