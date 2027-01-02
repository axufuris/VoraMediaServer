import { useState } from 'react';
import type { BookFormat, BookPerson, BookSeries } from '../../api/Books/bookService';
import type { NamedKind } from '../../api/Books/readingEditService';
import type { FavoriteKind } from '../../api/Favorites/favoriteService';
import { useFavorites } from '../../hooks/useFavorites';
import { bookCount, coverShape } from '../../utils/bookProgress';
import ActionMenu from '../Client/Primitives/ActionMenu';
import IconButton from '../Client/Primitives/IconButton';
import { HeartIcon } from '../Client/Primitives/ActionIcons';
import MediaCard from '../Client/Primitives/MediaCard';
import MediaGrid from '../Client/Primitives/MediaGrid';
import { menuSeparator, tidyMenu, type MenuEntry, type MenuPoint } from '../Client/Primitives/menuEntries';
import { isServerAdmin } from '../../utils/isServerAdmin';
import { useNameActions } from './Editing/useNameActions';
import { useBookActions } from './useBookActions';

interface Group {
    id: string;
    name: string;
    books: number;
    imageUrl?: string | null;
}

interface GroupGridProps {
    groups: Group[];
    kind: FavoriteKind;
    shape: 'circle' | ReturnType<typeof coverShape>;
    serverId?: string;
    onOpen: (id: string, name: string) => void;
    marksFor?: (id: string) => MenuEntry[];
    namesAs: NamedKind;
    onChanged?: () => void;
}

function GroupGrid({ groups, kind, shape, serverId, onOpen, marksFor, namesAs, onChanged }: GroupGridProps) {
    const { entriesFor, dialogs } = useNameActions({ serverId, onChanged });
    const favorites = useFavorites(serverId);
    const marks = (id: string) => marksFor ? [...marksFor(id), menuSeparator('marks')] : [];
    const [menu, setMenu] = useState<{ group: Group; at: MenuPoint } | null>(null);
    return (
        <>
            <MediaGrid size="sm">
                {groups.map(group => (
                    <MediaCard
                        key={group.id}
                        title={group.name}
                        captionLines={[bookCount(group.books)]}
                        imageUrl={group.imageUrl}
                        shape={shape}
                        fill
                        navId={group.id}
                        onClick={() => onOpen(group.id, group.name)}
                        onMenu={favorites.favorites || marksFor || isServerAdmin() ? at => setMenu({ group, at }) : undefined}
                    />
                ))}
            </MediaGrid>
            {menu && <ActionMenu at={menu.at} title={menu.group.name} entries={tidyMenu([...marks(menu.group.id), ...favorites.menuFor(kind, menu.group.id), ...entriesFor({ kind: namesAs, id: menu.group.id, name: menu.group.name })])} onClose={() => setMenu(null)} />}
            {dialogs}
        </>
    );
}

export function BookSeriesGrid({ series, format, ...rest }: { series: BookSeries[]; format: BookFormat } & Pick<GroupGridProps, 'serverId' | 'onOpen' | 'onChanged'>) {
    const { seriesMarks } = useBookActions(rest.serverId);
    return <GroupGrid {...rest} marksFor={id => seriesMarks(id, format, series.find(entry => entry.id === id)?.name ?? 'Series')} kind="series" namesAs="bookSeries" shape={coverShape(format)} groups={series.map(entry => ({ ...entry, imageUrl: entry.coverUrl }))} />;
}

export function BookPeopleGrid({ people, ...rest }: { people: BookPerson[] } & Pick<GroupGridProps, 'serverId' | 'onOpen' | 'onChanged'>) {
    return <GroupGrid {...rest} kind="people" namesAs="person" shape="circle" groups={people} />;
}

export function FavoriteButton({ kind, id, serverId }: { kind: FavoriteKind; id: string; serverId?: string }) {
    const { favorites, isFavorite, toggle } = useFavorites(serverId);
    if (!favorites) return null;
    const active = isFavorite(kind, id);
    return (
        <IconButton type="button" shape="square" surface="raised" className="h-10 w-10" aria-pressed={active} aria-label={active ? 'Remove from favorites' : 'Add to favorites'} title={active ? 'Remove from favorites' : 'Add to favorites'} style={active ? { color: 'var(--vora-accent-500)' } : undefined} onClick={() => { void toggle(kind, id); }}>
            <HeartIcon filled={active} />
        </IconButton>
    );
}
