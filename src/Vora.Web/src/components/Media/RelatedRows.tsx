import { useEffect, useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { mediaService, type RelatedRow } from '../../api/Media/mediaService';
import RecommendationRow from './RecommendationRow';

interface RelatedRowsProps {
    titleId: string;
    serverId?: string;
}

// The rows at the foot of a title's page: the rest of its collections, then
// similar titles. They are asked for once the page is drawn, and sit last, so
// the page never waits for them and nothing moves when they come.
export default function RelatedRows({ titleId, serverId }: RelatedRowsProps) {
    const navigate = useNavigate();
    const [found, setFound] = useState<{ titleId: string; rows: RelatedRow[] } | null>(null);

    useEffect(() => {
        let isMounted = true;
        mediaService.getRelated(titleId, serverId)
            .then(rows => { if (isMounted) setFound({ titleId, rows }); })
            .catch(() => { /* an older server has no such rows */ });
        return () => { isMounted = false; };
    }, [titleId, serverId]);

    if (found?.titleId !== titleId) return null;

    return (
        <>
            {found.rows.map(row => (
                <RecommendationRow
                    key={row.collectionId ?? row.kind}
                    list={{ title: row.title, weight: 0, items: row.items }}
                    serverId={serverId}
                    variant="section"
                    onMore={row.hasMore && row.collectionId ? () => navigate(serverId ? `/server/${serverId}/collection/${row.collectionId}` : `/collection/${row.collectionId}`) : undefined}
                />
            ))}
        </>
    );
}
