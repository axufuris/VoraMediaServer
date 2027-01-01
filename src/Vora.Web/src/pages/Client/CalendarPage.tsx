import { useEffect, useState, useMemo } from 'react';
import { useParams, useNavigate } from 'react-router-dom';
import { calendarService, type CalendarEventVM } from '../../api/Discovery/calendarService';
import PageHeader from '../../components/Client/Primitives/PageHeader';
import { StorageKeys } from '../../utils/storageKeys';
import {
    CalendarViewModes,
    daysInRange,
    isCalendarViewMode,
    rangeTitle,
    step,
    visibleRange,
    type CalendarViewMode,
} from '../../utils/calendarRange';
import { formatTime, isSameLocalDay, parseServerDate } from '../../utils/serverTime';
import IconButton from '../../components/Client/Primitives/IconButton';
import Chip from '../../components/Client/Primitives/Chip';
import CalendarFilters from '../../components/Calendar/CalendarFilters';
import { useCalendarBookMenu } from '../../components/Calendar/useCalendarBookMenu';
import { useMenuTrigger } from '../../hooks/useMenuTrigger';
import type { MenuPoint } from '../../components/Client/Primitives/menuEntries';
import { kindOf, passesFilter, readCalendarFilter, saveCalendarFilter, type CalendarFilter, type CalendarKind } from '../../utils/calendarFilter';

const VIEW_LABELS: Record<CalendarViewMode, string> = {
    month: 'Month',
    week: 'Week',
    day: 'Day',
};

const readSavedViewMode = (): CalendarViewMode => {
    const saved = localStorage.getItem(StorageKeys.calendarViewMode);
    return isCalendarViewMode(saved) ? saved : 'week';
};

interface EventTheme {
    background: string;
    border: string;
    text: string;
}

const getEventTheme = (mediaType: string): EventTheme => {
    switch (mediaType) {
        case 'Movie':
            return {
                background: 'color-mix(in srgb, var(--vora-accent-500) 18%, transparent)',
                border: 'color-mix(in srgb, var(--vora-accent-500) 45%, transparent)',
                text: 'var(--vora-accent-text)',
            };
        case 'Track':
        case 'Album':
            return {
                background: 'color-mix(in srgb, var(--vora-info-500) 18%, transparent)',
                border: 'color-mix(in srgb, var(--vora-info-500) 45%, transparent)',
                text: 'var(--vora-info-text)',
            };
        case 'EBook':
        case 'Audiobook':
        case 'Comic':
            return {
                background: 'color-mix(in srgb, var(--vora-text-primary) 18%, transparent)',
                border: 'color-mix(in srgb, var(--vora-text-primary) 45%, transparent)',
                text: 'var(--vora-text-secondary)',
            };
        case 'TvShow':
        case 'Episode':
        default:
            return {
                background: 'color-mix(in srgb, var(--vora-success-500) 18%, transparent)',
                border: 'color-mix(in srgb, var(--vora-success-500) 45%, transparent)',
                text: 'var(--vora-success-text)',
            };
    }
};

// A book comes out on a day, sent as midnight UTC, which is the evening before west of Greenwich.
const eventDate = (ev: CalendarEventVM) => parseServerDate(ev.mediaType in READING_LABELS ? ev.releaseDate.slice(0, 10) : ev.releaseDate);

const READING_LABELS: Record<string, string> = { EBook: 'E-book', Audiobook: 'Audiobook', Comic: 'Comic' };

const eventKindLabel = (ev: CalendarEventVM): string => READING_LABELS[ev.mediaType] ?? (ev.mediaType === 'Movie'
    ? (ev.releaseType === 'Theatrical' ? 'Theatrical' : 'Digital')
    : (ev.airTime ? formatTime(ev.releaseDate) : 'TV'));

type OpenEvent = (ev: CalendarEventVM, at: MenuPoint) => void;

interface EventHandlers {
    onEventClick: OpenEvent;
    menuFor: (ev: CalendarEventVM) => ((at: MenuPoint) => void) | undefined;
}

const under = (element: HTMLElement): MenuPoint => {
    const box = element.getBoundingClientRect();
    return { x: box.left, y: box.bottom };
};

function AgendaEvent({ ev, onEventClick, menuFor }: { ev: CalendarEventVM } & EventHandlers) {
    const theme = getEventTheme(ev.mediaType);
    const trigger = useMenuTrigger(menuFor(ev));
    return (
        <button
            {...trigger}
            type="button"
            onClick={event => onEventClick(ev, under(event.currentTarget))}
            className="flex w-full cursor-pointer items-center gap-3 rounded-lg p-3 text-left transition-colors"
            style={{ ...trigger?.style, background: theme.background, border: `1px solid ${theme.border}` }}
        >
            <span className="w-24 shrink-0 text-xs font-bold uppercase max-md:w-20" style={{ color: theme.text }}>
                {eventKindLabel(ev)}
            </span>
            <span className="min-w-0 flex-1">
                <span className="block truncate text-sm font-semibold" style={{ color: 'var(--vora-text-primary)' }}>{ev.title}</span>
                {ev.subTitle && <span className="block truncate text-xs" style={{ color: 'var(--vora-text-muted)' }}>{ev.subTitle}</span>}
            </span>
            <span className="flex shrink-0 items-center gap-1.5">
                {ev.isWatchlisted && <span className="h-2 w-2 rounded-full" title="On Watchlist" style={{ background: 'var(--vora-info-500)' }} />}
                {ev.isInLibrary && <span className="h-2 w-2 rounded-full" title="In Library" style={{ background: 'var(--vora-success-500)' }} />}
            </span>
        </button>
    );
}

function GridEvent({ ev, onEventClick, menuFor }: { ev: CalendarEventVM } & EventHandlers) {
    const theme = getEventTheme(ev.mediaType);
    const trigger = useMenuTrigger(menuFor(ev));
    return (
        <button
            {...trigger}
            type="button"
            onClick={event => onEventClick(ev, under(event.currentTarget))}
            className="block w-full cursor-pointer rounded-md p-1.5 text-left transition-all hover:scale-[1.02]"
            style={{
                ...trigger?.style,
                background: theme.background,
                border: `1px solid ${theme.border}`,
            }}
        >
            <div className="mb-0.5 flex items-center justify-between gap-1">
                <span className="truncate text-[10px] font-bold uppercase" style={{ color: theme.text }}>
                    {eventKindLabel(ev)}
                </span>
                <div className="flex shrink-0 items-center gap-1">
                    {ev.isWatchlisted && <span className="h-1.5 w-1.5 rounded-full" title="On Watchlist" style={{ background: 'var(--vora-info-500)' }} />}
                    {ev.isInLibrary && <span className="h-1.5 w-1.5 rounded-full" title="In Library" style={{ background: 'var(--vora-success-500)' }} />}
                </div>
            </div>
            <div className="truncate text-xs font-semibold" style={{ color: 'var(--vora-text-primary)' }}>{ev.title}</div>
            {ev.subTitle && <div className="truncate text-[10px]" style={{ color: 'var(--vora-text-muted)' }}>{ev.subTitle}</div>}
        </button>
    );
}

function DayAgenda({ day, events, ...handlers }: {
    day: Date | undefined;
    events: CalendarEventVM[];
} & EventHandlers) {
    if (!day) return null;

    if (events.length === 0) {
        return (
            <div className="flex flex-1 items-center justify-center p-10 text-sm" style={{ color: 'var(--vora-text-muted)' }}>
                Nothing releases on this day.
            </div>
        );
    }

    return (
        <div className="flex-1 space-y-2 overflow-y-auto p-4" style={{ background: 'var(--vora-bg-canvas)' }}>
            {events.map(ev => <AgendaEvent key={ev.id} ev={ev} {...handlers} />)}
        </div>
    );
}

function RangeAgenda({ days, eventsOn, emptyLabel, ...handlers }: {
    days: Date[];
    eventsOn: (day: Date) => CalendarEventVM[];
    emptyLabel: string;
} & EventHandlers) {
    if (days.length === 0) {
        return (
            <div className="p-10 text-center text-sm" style={{ color: 'var(--vora-text-muted)' }}>
                {emptyLabel}
            </div>
        );
    }

    const today = new Date().toDateString();

    return (
        <div style={{ background: 'var(--vora-bg-canvas)' }}>
            {days.map((day, idx) => {
                const isToday = day.toDateString() === today;
                const dayEvents = eventsOn(day);
                return (
                    <section
                        key={day.toDateString()}
                        aria-label={day.toLocaleDateString(undefined, { weekday: 'long', month: 'long', day: 'numeric' })}
                        className="p-3"
                        style={idx > 0 ? { borderTop: '1px solid var(--vora-border-subtle)' } : undefined}
                    >
                        <h3
                            className="m-0 mb-2 text-xs font-semibold uppercase tracking-widest"
                            style={{ color: isToday ? 'var(--vora-accent-text)' : 'var(--vora-text-muted)' }}
                        >
                            {day.toLocaleDateString(undefined, { weekday: 'short', month: 'short', day: 'numeric' })}
                            {isToday && ' · Today'}
                        </h3>
                        {dayEvents.length === 0 ? (
                            <p className="m-0 text-sm" style={{ color: 'var(--vora-text-disabled)' }}>Nothing releases.</p>
                        ) : (
                            <div className="space-y-2">
                                {dayEvents.map(ev => <AgendaEvent key={ev.id} ev={ev} {...handlers} />)}
                            </div>
                        )}
                    </section>
                );
            })}
        </div>
    );
}

interface CalendarPageProps {
    embedded?: boolean;
}

export default function CalendarPage({ embedded = false }: CalendarPageProps = {}) {
    const { serverId } = useParams<{ serverId?: string }>();
    const navigate = useNavigate();

    const [events, setEvents] = useState<CalendarEventVM[]>([]);
    const [currentDate, setCurrentDate] = useState(new Date());
    const [viewMode, setViewMode] = useState<CalendarViewMode>(readSavedViewMode);
    const [filter, setFilter] = useState<CalendarFilter>(readCalendarFilter);
    const [revision, setRevision] = useState(0);
    const [seenKinds, setSeenKinds] = useState<CalendarKind[]>([]);

    const { startDate, endDate, daysInGrid } = useMemo(() => {
        const { start, end } = visibleRange(viewMode, currentDate);
        return { startDate: start, endDate: end, daysInGrid: daysInRange(start, end) };
    }, [viewMode, currentDate]);

    const viewKey = `${serverId ?? ''} ${startDate.toISOString()} ${endDate.toISOString()}`;
    const [loadedView, setLoadedView] = useState<string | null>(null);
    const isLoading = loadedView !== viewKey;

    useEffect(() => {
        let current = true;
        calendarService.getEvents(startDate, endDate, serverId)
            .then(data => {
                if (!current) return;
                setEvents(data);
                setSeenKinds(seen => [...new Set([...seen, ...data.map(kindOf)])]);
            })
            .catch(error => console.error('Failed to fetch calendar events', error))
            .finally(() => { if (current) setLoadedView(viewKey); });
        return () => { current = false; };
    }, [startDate, endDate, serverId, revision, viewKey]);

    const handlePrevious = () => setCurrentDate(step(viewMode, currentDate, -1));
    const handleNext = () => setCurrentDate(step(viewMode, currentDate, 1));
    const handleToday = () => setCurrentDate(new Date());

    const handleViewModeChange = (mode: CalendarViewMode) => {
        setViewMode(mode);
        localStorage.setItem(StorageKeys.calendarViewMode, mode);
    };

    const handleFilterChange = (next: CalendarFilter) => {
        setFilter(next);
        saveCalendarFilter(next);
    };

    const bookMenu = useCalendarBookMenu(serverId, () => setRevision(count => count + 1));

    const handleEventClick: OpenEvent = (ev, at) => {
        const baseRoute = serverId ? `/server/${serverId}` : '';
        if (ev.mediaType in READING_LABELS) {
            if (ev.libraryItemId) navigate(`${baseRoute}/${ev.mediaType === 'Comic' ? 'comic-series' : 'book'}/${ev.libraryItemId}`);
            else bookMenu.openerFor(ev)?.(at);
            return;
        }
        if (ev.libraryItemId) {
            navigate(`${baseRoute}/media/${ev.libraryItemId}`);
        } else if (ev.externalId && ev.externalProviderId && ev.externalId !== '0') {
            const discType = ev.mediaType === 'Episode' ? 'TvShow' : ev.mediaType;
            navigate(`${baseRoute}/discovery/${ev.externalProviderId}/${discType}/${ev.externalId}`);
        }
    };

    const rangeLabel = rangeTitle(viewMode, currentDate);

    const eventsOn = (day: Date | undefined) => day
        ? events.filter(e => passesFilter(e, filter) && isSameLocalDay(eventDate(e), day))
        : [];

    const handlers: EventHandlers = { onEventClick: handleEventClick, menuFor: bookMenu.openerFor };

    const agendaDays = viewMode === 'month'
        ? daysInGrid.filter(day => day.getMonth() === currentDate.getMonth() && eventsOn(day).length > 0)
        : daysInGrid;

    const viewToggle = (
        <div
            className="flex items-center gap-1 rounded-full p-1"
            style={{ background: 'var(--vora-bg-surface)', border: '1px solid var(--vora-border-subtle)' }}
            role="group"
            aria-label="Calendar view"
        >
            {CalendarViewModes.map(mode => {
                const isActive = mode === viewMode;
                return (
                    <Chip size="sm" selected={isActive}
                        key={mode}
                        type="button"
                        onClick={() => handleViewModeChange(mode)}
                        aria-pressed={isActive}
                    >
                        {VIEW_LABELS[mode]}
                    </Chip>
                );
            })}
        </div>
    );

    const rangeControls = (
        <div
            className="flex items-center gap-2 rounded-full p-1.5 max-md:w-full max-md:justify-between"
            style={{ background: 'var(--vora-bg-surface)', border: '1px solid var(--vora-border-subtle)' }}
        >
            <IconButton
                type="button"
                onClick={handlePrevious}
                aria-label={`Previous ${viewMode}`}
                className="h-8 w-8"
                style={{ color: 'var(--vora-text-secondary)' }}
            >
                <svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2"><polyline points="15 18 9 12 15 6" /></svg>
            </IconButton>
            <Chip size="sm" selected
                type="button"
                onClick={handleToday}
            >
                Today
            </Chip>
            <h2 className="m-0 w-44 text-center text-sm font-semibold max-md:w-auto max-md:min-w-0 max-md:flex-1" style={{ color: 'var(--vora-text-primary)' }}>{rangeLabel}</h2>
            <IconButton
                type="button"
                onClick={handleNext}
                aria-label={`Next ${viewMode}`}
                className="h-8 w-8"
                style={{ color: 'var(--vora-text-secondary)' }}
            >
                <svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2"><polyline points="9 18 15 12 9 6" /></svg>
            </IconButton>
        </div>
    );

    const navAction = (
        <div className="flex flex-wrap items-center gap-2">
            {viewToggle}
            {rangeControls}
        </div>
    );

    return (
        <div className="flex h-full min-h-0 flex-col pb-6 max-md:h-auto">
            {embedded ? (
                <div className="flex justify-end px-8 max-md:px-4 pt-4">
                    {navAction}
                </div>
            ) : (
                <PageHeader
                    title="Release Calendar"
                    subtitle="Track upcoming movies, episodes, and watchlist drops."
                    actions={navAction}
                />
            )}

            <div className="px-8 pb-4 max-md:px-4">
                <CalendarFilters filter={filter} seen={seenKinds} onChange={handleFilterChange} />
            </div>
            {bookMenu.menu}

            <div className="relative flex min-h-0 flex-1 flex-col px-8 max-md:px-4">
                {isLoading && (
                    <div
                        className="pointer-events-none absolute inset-x-8 inset-y-0 z-10 max-md:inset-x-4 flex items-center justify-center rounded-2xl text-sm font-semibold backdrop-blur-sm"
                        style={{ background: 'color-mix(in srgb, var(--vora-bg-canvas) 50%, transparent)', color: 'var(--vora-accent-text)' }}
                    >
                        Loading events…
                    </div>
                )}

                <div
                    className="flex min-h-[500px] flex-1 flex-col overflow-hidden rounded-2xl max-md:min-h-0 max-md:flex-none"
                    style={{ background: 'var(--vora-bg-surface)', border: '1px solid var(--vora-border-subtle)' }}
                >
                    {viewMode === 'day' ? (
                        <DayAgenda
                            day={daysInGrid[0]}
                            events={eventsOn(daysInGrid[0])}
                            {...handlers}
                        />
                    ) : (<>
                    <div className="md:hidden">
                        <RangeAgenda
                            days={agendaDays}
                            eventsOn={eventsOn}
                            emptyLabel="Nothing releases this month."
                            {...handlers}
                        />
                    </div>
                    <div className="contents max-md:hidden">
                        <div
                            className="grid shrink-0 grid-cols-7 gap-px"
                            style={{ background: 'var(--vora-border-subtle)', borderBottom: '1px solid var(--vora-border-subtle)' }}
                        >
                            {['Sun', 'Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat'].map(day => (
                                <div
                                    key={day}
                                    className="py-2 text-center text-xs font-semibold uppercase tracking-widest"
                                    style={{ background: 'var(--vora-bg-canvas)', color: 'var(--vora-text-muted)' }}
                                >
                                    {day}
                                </div>
                            ))}
                        </div>

                        <div
                            className="grid min-h-0 flex-1 grid-cols-7 gap-px"
                            style={{ background: 'var(--vora-border-subtle)', gridTemplateRows: `repeat(${daysInGrid.length / 7}, minmax(0, 1fr))` }}
                        >
                            {daysInGrid.map((day, idx) => {
                                const isCurrentMonth = viewMode === 'week' || day.getMonth() === currentDate.getMonth();
                                const isToday = new Date().toDateString() === day.toDateString();
                                const dayEvents = eventsOn(day);

                                return (
                                    <div
                                        key={idx}
                                        className="flex min-h-0 flex-col p-2 transition-colors"
                                        style={{
                                            background: isCurrentMonth ? 'var(--vora-bg-canvas)' : 'color-mix(in srgb, var(--vora-bg-canvas) 65%, transparent)',
                                            opacity: isCurrentMonth ? 1 : 0.5,
                                        }}
                                    >
                                        <div className="mb-1 flex shrink-0 items-start justify-between">
                                            <span
                                                className="flex h-6 w-6 items-center justify-center rounded-full text-xs font-semibold"
                                                style={isToday
                                                    ? { background: 'var(--vora-accent-500)', color: 'var(--vora-accent-contrast)', boxShadow: '0 0 0 2px var(--vora-accent-soft)' }
                                                    : { color: 'var(--vora-text-muted)' }}
                                            >
                                                {day.getDate()}
                                            </span>
                                        </div>

                                        <div className="flex-1 space-y-1.5 overflow-y-auto pr-0.5">
                                            {dayEvents.map(ev => <GridEvent key={ev.id} ev={ev} {...handlers} />)}
                                        </div>
                                    </div>
                                );
                            })}
                        </div>
                    </div>
                    </>)}
                </div>

                <div className="mt-4 flex shrink-0 flex-wrap justify-center gap-x-8 gap-y-2 text-[11px] font-medium" style={{ color: 'var(--vora-text-muted)' }}>
                    <div className="flex items-center gap-2">
                        <span className="h-2.5 w-2.5 rounded" style={{ background: 'color-mix(in srgb, var(--vora-accent-500) 30%, transparent)', border: '1px solid color-mix(in srgb, var(--vora-accent-500) 50%, transparent)' }} />
                        Movies
                    </div>
                    <div className="flex items-center gap-2">
                        <span className="h-2.5 w-2.5 rounded" style={{ background: 'color-mix(in srgb, var(--vora-success-500) 30%, transparent)', border: '1px solid color-mix(in srgb, var(--vora-success-500) 50%, transparent)' }} />
                        TV Shows
                    </div>
                    <div className="flex items-center gap-2">
                        <span className="h-2.5 w-2.5 rounded" style={{ background: 'color-mix(in srgb, var(--vora-info-500) 30%, transparent)', border: '1px solid color-mix(in srgb, var(--vora-info-500) 50%, transparent)' }} />
                        Music
                    </div>
                    {events.some(ev => ev.mediaType in READING_LABELS) && (
                        <div className="flex items-center gap-2">
                            <span className="h-2.5 w-2.5 rounded" style={{ background: 'color-mix(in srgb, var(--vora-text-primary) 30%, transparent)', border: '1px solid color-mix(in srgb, var(--vora-text-primary) 50%, transparent)' }} />
                            Books and comics
                        </div>
                    )}
                    <div className="hidden h-3 w-px sm:block" style={{ background: 'var(--vora-border-subtle)' }} />
                    <div className="flex items-center gap-2">
                        <span className="h-1.5 w-1.5 rounded-full" style={{ background: 'var(--vora-info-500)' }} />
                        On Watchlist
                    </div>
                    <div className="flex items-center gap-2">
                        <span className="h-1.5 w-1.5 rounded-full" style={{ background: 'var(--vora-success-500)' }} />
                        In Library
                    </div>
                </div>
            </div>
        </div>
    );
}
