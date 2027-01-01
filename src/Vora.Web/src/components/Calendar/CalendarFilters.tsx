import Chip from '../Client/Primitives/Chip';
import { CalendarKinds, type CalendarFilter, type CalendarKind } from '../../utils/calendarFilter';

const KIND_LABELS: Record<CalendarKind, string> = {
    movies: 'Movies', shows: 'TV Shows', music: 'Music', books: 'Books', audiobooks: 'Audiobooks', comics: 'Comics',
};

interface CalendarFiltersProps {
    filter: CalendarFilter;
    // The kinds that have turned up since the page opened. The rest are left out, so a
    // server without books has no Books chip.
    seen: CalendarKind[];
    onChange: (filter: CalendarFilter) => void;
}

export default function CalendarFilters({ filter, seen, onChange }: CalendarFiltersProps) {
    const shown = CalendarKinds.filter(kind => kind === 'movies' || kind === 'shows' || seen.includes(kind) || filter.kinds.includes(kind));
    const toggle = (kind: CalendarKind) => onChange({
        ...filter,
        kinds: filter.kinds.includes(kind) ? filter.kinds.filter(picked => picked !== kind) : [...filter.kinds, kind],
    });

    return (
        <div className="flex flex-wrap items-center gap-2" role="group" aria-label="Show on the calendar">
            <Chip size="sm" type="button" selected={filter.kinds.length === 0} aria-pressed={filter.kinds.length === 0} onClick={() => onChange({ ...filter, kinds: [] })}>
                All
            </Chip>
            {shown.map(kind => (
                <Chip key={kind} size="sm" type="button" selected={filter.kinds.includes(kind)} aria-pressed={filter.kinds.includes(kind)} onClick={() => toggle(kind)}>
                    {KIND_LABELS[kind]}
                </Chip>
            ))}
            <span className="mx-1 h-5 w-px" style={{ background: 'var(--vora-border-subtle)' }} aria-hidden="true" />
            <Chip
                size="sm"
                type="button"
                selected={filter.followedOnly}
                aria-pressed={filter.followedOnly}
                title="Your watchlist, and the shows and series you have started"
                onClick={() => onChange({ ...filter, followedOnly: !filter.followedOnly })}
            >
                Only what I follow
            </Chip>
        </div>
    );
}
