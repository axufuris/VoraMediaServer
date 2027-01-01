import { useEffect, useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { readingRequestService, type ReadingType } from '../../api/Discovery/readingRequestService';
import { watchlistService, type WatchlistItem } from '../../api/Watchlist/watchlistService';
import { useDialog } from '../../dialogs';
import { useFeatureFlags } from '../../hooks/useFeatureFlags';
import { coverShape } from '../../utils/bookProgress';
import { readingPath } from '../../utils/discoveryNavigation';
import ActionMenu from '../Client/Primitives/ActionMenu';
import MediaCard from '../Client/Primitives/MediaCard';
import MediaGrid from '../Client/Primitives/MediaGrid';
import { LibraryStatusBadge } from '../Client/Primitives/WatchedBadge';
import { menuAction, type MenuPoint } from '../Client/Primitives/menuEntries';
import { wantedLabel } from './wantedBook';
import { hiddenCoverIcon } from './spoilers';

interface WantedBooksProps {
    items: WatchlistItem[];
    type: ReadingType;
    serverId?: string;
    onChanged: () => void;
}

const GO_TO: Record<ReadingType, string> = { EBook: 'Go to book', Audiobook: 'Go to book', Comic: 'Go to series' };

const caption = (item: WatchlistItem) => (item.type === 'Comic' ? item.releaseDate?.slice(0, 4) : item.author);

/** The E-books, Audiobooks or Comics tab of the watchlist. */
export default function WantedBooks({ items, type, serverId, onChanged }: WantedBooksProps) {
    const navigate = useNavigate();
    const dialog = useDialog();
    const { discover } = useFeatureFlags();
    const [requestable, setRequestable] = useState<ReadingType[]>([]);
    const [menu, setMenu] = useState<{ item: WatchlistItem; at: MenuPoint } | null>(null);
    const prefix = serverId ? `/server/${serverId}` : '';

    useEffect(() => {
        if (!discover) return;
        let current = true;
        readingRequestService.getTypes(serverId).then(types => { if (current) setRequestable(types.map(known => known.type)); });
        return () => { current = false; };
    }, [discover, serverId]);

    const openInLibrary = (item: WatchlistItem) => navigate(readingPath(type, item.mediaItemId ?? '', serverId));
    const findToRequest = (item: WatchlistItem) =>
        navigate(`${prefix}/discovery/books?${new URLSearchParams({ type, q: [item.title, item.author?.split(',')[0]].filter(Boolean).join(' ') })}`);
    const canRequest = (item: WatchlistItem) => discover && !item.mediaItemId && !item.isRequested && requestable.includes(type);

    const remove = async (item: WatchlistItem) => {
        try {
            await watchlistService.toggle(
                item.mediaItemId ? { mediaItemId: item.mediaItemId } : { externalId: item.externalId, providerId: item.providerId },
                { type: item.type, title: item.title, author: item.author ?? undefined },
                serverId,
            );
            onChanged();
        } catch (error) {
            console.error('Failed to change the watchlist', error);
            await dialog.alert({ title: 'Could not save that', message: 'Please try again.', tone: 'danger' });
        }
    };

    const opener = (item: WatchlistItem) => {
        if (item.mediaItemId) return () => openInLibrary(item);
        return canRequest(item) ? () => findToRequest(item) : undefined;
    };

    const groups = [
        { title: 'In Library', items: items.filter(item => item.mediaItemId) },
        { title: 'Not Yet in Library', items: items.filter(item => !item.mediaItemId) },
    ].filter(group => group.items.length > 0);

    return (
        <>
            {groups.map(group => (
                <section key={group.title} className="mb-10">
                    <h2 className="m-0 mb-4 text-base font-semibold" style={{ color: 'var(--vora-text-muted)', letterSpacing: '0.04em' }}>{group.title}</h2>
                    <MediaGrid>
                        {group.items.map(item => (
                            <MediaCard
                                key={item.id}
                                fill
                                title={item.title}
                                captionLines={[caption(item)].filter(line => line != null)}
                                imageUrl={item.posterUrl}
                                placeholderIcon={item.hidesSpoilers ? hiddenCoverIcon : undefined}
                                uncachedImage={!item.mediaItemId}
                                shape={coverShape(type)}
                                badge={!item.mediaItemId && item.isRequested ? <LibraryStatusBadge status="requested" /> : undefined}
                                navId={item.id}
                                onClick={opener(item)}
                                onMenu={at => setMenu({ item, at })}
                            />
                        ))}
                    </MediaGrid>
                </section>
            ))}
            {menu && (
                <ActionMenu
                    at={menu.at}
                    title={menu.item.title}
                    entries={[
                        ...(menu.item.mediaItemId ? [menuAction('open', GO_TO[type], () => openInLibrary(menu.item))] : []),
                        ...(canRequest(menu.item) ? [menuAction('request', 'Find it to request', () => findToRequest(menu.item))] : []),
                        menuAction('remove', wantedLabel(type, true), () => { void remove(menu.item); }),
                    ]}
                    onClose={() => setMenu(null)}
                />
            )}
        </>
    );
}
