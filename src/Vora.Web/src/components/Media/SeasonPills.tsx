import type { Season } from '../../api/Media/mediaService';
import { seasonName } from '../../utils/seasonLabel';
import PillNav, { type Pill } from '../Client/Primitives/PillNav';

interface SeasonPillsProps {
    seasons: Season[];
    // The season whose page this is; none on the show's own page.
    currentId?: string;
    onPick: (season: Season) => void;
    // The show the seasons belong to: its pill comes first, lit on the show's
    // own page and opening it from a season page.
    showTitle?: string;
    onPickShow?: () => void;
    showIsCurrent?: boolean;
}

// The show and its seasons at the top of a show or season page, as the TV
// apps' season tabs, so the show or another season is one click away. A long
// run of seasons scrolls rather than wrapping, so the hero keeps its height.
export default function SeasonPills({ seasons, currentId, onPick, showTitle, onPickShow, showIsCurrent = false }: SeasonPillsProps) {
    const pills: Pill[] = seasons.map(season => ({
        key: season.id,
        label: seasonName(season.seasonNumber, season.title),
        current: season.id === currentId,
        onPick: () => onPick(season),
    }));
    if (onPickShow || showIsCurrent) {
        pills.unshift({ key: 'show', label: 'Show', current: showIsCurrent, onPick: onPickShow, title: showTitle, name: showTitle ? `Show: ${showTitle}` : 'Show' });
    }
    return <PillNav label="Seasons" pills={pills} />;
}
