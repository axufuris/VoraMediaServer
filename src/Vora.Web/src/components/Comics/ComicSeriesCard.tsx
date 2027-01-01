import type { MouseEvent } from 'react';
import type { ComicSeriesItem } from '../../api/Comics/comicService';
import { seriesFacts } from '../../utils/comicLabels';
import MediaCard from '../Client/Primitives/MediaCard';
import type { MenuPoint } from '../Client/Primitives/menuEntries';
import type { ComicActions } from './useComicActions';

interface ComicSeriesCardProps {
    series: ComicSeriesItem;
    actions: ComicActions;
    onMenu: (series: ComicSeriesItem, at: MenuPoint) => void;
    size?: 'sm' | 'md';
    fill?: boolean;
    onRemove?: (e: MouseEvent) => void;
    picked?: boolean;
    onPick?: (seriesId: string) => void;
}

export default function ComicSeriesCard({ series, actions, onMenu, size = 'sm', fill, onRemove, picked, onPick }: ComicSeriesCardProps) {
    return (
        <MediaCard
            title={series.title}
            captionLines={[seriesFacts(series)]}
            imageUrl={series.coverUrl}
            size={size}
            fill={fill}
            unplayedCount={series.unread}
            isPlayed={series.issues > 0 && series.unread === 0}
            navId={series.id}
            onRemove={onRemove}
            picked={onPick && picked === true}
            onClick={() => (onPick ?? actions.openSeries)(series.id)}
            onMenu={onPick ? undefined : at => onMenu(series, at)}
            onPlay={onPick ? undefined : () => { void actions.readSeries(series.id); }}
            playLabel={`Read ${series.title}`}
        />
    );
}
