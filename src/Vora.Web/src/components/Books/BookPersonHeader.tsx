import { useEffect, useState } from 'react';
import { bookService, type BookPersonDetails } from '../../api/Books/bookService';
import ArtImage from '../Client/Primitives/ArtImage';
import ExpandableText from '../Client/Primitives/ExpandableText';
import CatalogCredits from './CatalogCredits';

export default function BookPersonHeader({ personId, serverId }: { personId: string; serverId?: string }) {
    const [person, setPerson] = useState<BookPersonDetails | null>(null);

    useEffect(() => {
        let current = true;
        bookService.getPerson(personId, serverId)
            .then(found => { if (current) setPerson(found); })
            .catch(error => console.error('Failed to load the person', error));
        return () => { current = false; };
    }, [personId, serverId]);

    if (person?.id !== personId || (!person.imageUrl && !person.biography && !person.otherNames?.length)) return null;
    return (
        <div className="mb-6 flex items-start gap-6 max-md:flex-col max-md:items-center max-md:gap-4">
            {person.imageUrl && (
                <div className="aspect-square w-32 shrink-0 overflow-hidden rounded-full">
                    <ArtImage src={person.imageUrl} alt={person.name} variant="actor" />
                </div>
            )}
            <div className="min-w-0 max-w-3xl">
                {person.otherNames && person.otherNames.length > 0 && <p className="m-0 mb-3 text-sm" style={{ color: 'var(--vora-text-secondary)' }}>Also known as {person.otherNames.join(', ')}</p>}
                {person.biography && <ExpandableText text={person.biography} lines={5} className="text-sm leading-relaxed" style={{ color: 'var(--vora-text-secondary)' }} />}
                <CatalogCredits credits={person.credits} className="mt-3" />
            </div>
        </div>
    );
}
