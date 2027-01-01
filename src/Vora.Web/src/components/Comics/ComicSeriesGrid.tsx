import { useState } from 'react';
import { comicService, type ComicSeriesDetails, type ComicSeriesItem } from '../../api/Comics/comicService';
import { useDialog } from '../../dialogs';
import { useCardsInSteps } from '../../hooks/useCardsInSteps';
import MediaGrid from '../Client/Primitives/MediaGrid';
import ComicSeriesCard from './ComicSeriesCard';
import type { Selection } from '../Books/Selecting/useSelection';
import { menuAction } from '../Client/Primitives/menuEntries';
import { isServerAdmin } from '../../utils/isServerAdmin';
import ComicMatchModal from './ComicMatchModal';
import { useComicActions } from './useComicActions';
import { useComicSeriesMenu } from './useComicSeriesMenu';

interface ComicSeriesGridProps {
    series: ComicSeriesItem[];
    serverId?: string;
    onChanged: () => void;
    selection?: Selection;
}

export default function ComicSeriesGrid({ series, serverId, onChanged, selection }: ComicSeriesGridProps) {
    const dialog = useDialog();
    const [matching, setMatching] = useState<ComicSeriesDetails | null>(null);
    const actions = useComicActions(serverId, onChanged);
    const { openMenu, menu } = useComicSeriesMenu(actions, serverId);
    const shown = useCardsInSteps(series.length, 80);
    const match = async (seriesId: string) => {
        try {
            const details = await comicService.getSeries(seriesId, serverId);
            if (details.runs.length === 1) setMatching(details);
            else actions.openSeries(seriesId);
        } catch (error) {
            console.error('Failed to open the series', error);
            await dialog.alert({ title: 'Could not open the series', message: 'Please try again.', tone: 'danger' });
        }
    };
    return (
        <>
            <MediaGrid size="sm">
                {series.slice(0, shown).map(entry => (
                    <ComicSeriesCard key={entry.id} series={entry} actions={actions} onMenu={(each, at) => openMenu(each, at, isServerAdmin() ? [menuAction('match', 'Fix match…', () => { void match(each.id); })] : [])} picked={selection?.ids.has(entry.id)} onPick={selection?.isOn ? selection.toggle : undefined} fill />
                ))}
            </MediaGrid>
            {menu}
            {matching && <ComicMatchModal series={matching} run={matching.runs[0]} serverId={serverId} onClose={() => setMatching(null)} onMatched={onChanged} />}
        </>
    );
}
