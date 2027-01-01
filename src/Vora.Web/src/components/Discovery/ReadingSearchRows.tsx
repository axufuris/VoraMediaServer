import { useEffect, useState } from 'react';
import { discoveryService, type DiscoveryItem } from '../../api/Discovery/discoveryService';
import type { ReadingType } from '../../api/Discovery/readingRequestService';
import { READING_TYPES, SECTION_NAMES, sectionOf } from '../../utils/readingType';
import MediaGrid from '../Client/Primitives/MediaGrid';
import DiscoveryCard from './DiscoveryCard';

// Three kinds share the page with everything else, so each shows its best matches. Its Discover tab has them all.
const SHOWN = 12;

interface ReadingSearchRowsProps {
    query: string;
    serverId?: string;
    onFound: (found: boolean) => void;
}

interface FoundSection {
    type: ReadingType;
    items: DiscoveryItem[];
}

/** Books, audiobooks and comics from Discover on the search page. Each kind appears when its own search is done. */
export default function ReadingSearchRows({ query, serverId, onFound }: ReadingSearchRowsProps) {
    const [found, setFound] = useState<{ key: string; sections: FoundSection[] }>({ key: '', sections: [] });
    const key = `${serverId ?? ''}|${query}`;

    useEffect(() => {
        let cancelled = false;
        onFound(false);

        const searchOne = async (type: ReadingType) => {
            const items = await discoveryService.searchReading(type, query, serverId);
            if (cancelled || items.length === 0) return;
            setFound(shown => ({ key, sections: [...(shown.key === key ? shown.sections : []).filter(section => section.type !== type), { type, items }] }));
            onFound(true);
        };

        discoveryService.getAdminConfigs(serverId)
            .then(rows => {
                if (cancelled) return;
                const types = READING_TYPES.filter(type => rows.some(row => sectionOf(row) === type));
                types.forEach(type => { searchOne(type).catch(error => console.error(`Discover search for ${type} failed`, error)); });
            })
            .catch(error => console.error('Failed to read the Discover rows', error));
        return () => { cancelled = true; };
    }, [key, query, serverId, onFound]);

    const sections = found.key === key ? found.sections : [];
    return (
        <>
            {READING_TYPES.flatMap(type => sections.filter(section => section.type === type)).map(({ type, items }) => (
                <MediaGrid key={type} title={`${SECTION_NAMES[type]} in Discover`}>
                    {items.slice(0, SHOWN).map(item => <DiscoveryCard key={`${item.providerId}-${item.externalId}`} item={item} serverId={serverId} fill />)}
                </MediaGrid>
            ))}
        </>
    );
}
