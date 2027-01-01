import { useCallback, useEffect, useState } from 'react';
import { recommendationService, type ReadingRecommendationList } from '../../api/Discovery/recommendationService';
import { useSignalREvent } from '../../hooks/useSignalREvent';
import { errorDetail } from '../../utils/apiError';
import Button from '../Client/Primitives/Button';
import EmptyState from '../Client/Primitives/EmptyState';
import MediaRow, { MediaRowItem } from '../Client/Primitives/MediaRow';
import RecommendationTitle from '../Media/RecommendationTitle';
import BookTile from './BookTile';

interface ReadingRowsProps {
    lists: ReadingRecommendationList[];
    serverId?: string;
    onChanged: () => void;
}

const drawn = (list: ReadingRecommendationList) => list.entries.flatMap(entry => (entry.kind === 'Book' && entry.book ? [entry.book] : []));

function ReadingRows({ lists, serverId, onChanged }: ReadingRowsProps) {
    return lists.filter(list => drawn(list).length > 0).sort((a, b) => a.weight - b.weight).map(list => (
        <MediaRow key={`${list.type}-${list.title}`} title={<RecommendationTitle title={list.title} isAi={list.isAi} />} rowKey={list.title} subtitle={list.description}>
            {drawn(list).map(book => (
                <MediaRowItem key={book.id}>
                    <BookTile book={book} size="md" serverId={serverId} onChanged={onChanged} />
                </MediaRowItem>
            ))}
        </MediaRow>
    ));
}

export function HomeReadingForYou({ serverId, excludeLibraryIds }: { serverId?: string; excludeLibraryIds: string[] }) {
    const [lists, setLists] = useState<ReadingRecommendationList[] | null>(null);
    const [version, setVersion] = useState(0);
    const reload = useCallback(() => setVersion(count => count + 1), []);
    useSignalREvent('ReadingStateChanged', reload);

    useEffect(() => {
        let current = true;
        recommendationService.getReading(serverId, excludeLibraryIds)
            .then(found => { if (current) setLists(found); })
            .catch(() => { if (current) setLists([]); });
        return () => { current = false; };
    }, [serverId, excludeLibraryIds, version]);

    return lists && <ReadingRows lists={lists} serverId={serverId} onChanged={reload} />;
}

export function LibraryReadingForYou({ libraryId, listens, serverId, version, onChanged }: { libraryId: string; listens: boolean; serverId?: string; version: number; onChanged: () => void }) {
    const [lists, setLists] = useState<ReadingRecommendationList[] | null>(null);
    const [failure, setFailure] = useState<string | null>(null);

    useEffect(() => {
        let current = true;
        recommendationService.getLibraryReading(libraryId, serverId)
            .then(found => {
                if (!current) return;
                setLists(found);
                setFailure(null);
            })
            .catch(error => { if (current) setFailure(errorDetail(error, "The server couldn't load these rows")); });
        return () => { current = false; };
    }, [libraryId, serverId, version]);

    if (failure) return <EmptyState title="Couldn't load For You" description={failure} action={<Button type="button" onClick={onChanged}>Try again</Button>} />;
    if (lists === null) return <div className="vora-skeleton mx-8 h-72 max-md:mx-4" />;
    if (!lists.some(list => drawn(list).length > 0)) {
        return <EmptyState title="Nothing to suggest yet" description={`${listens ? 'Listen to' : 'Read'}, rate or favorite a few books and suggestions appear here.`} />;
    }
    return <ReadingRows lists={lists} serverId={serverId} onChanged={onChanged} />;
}
