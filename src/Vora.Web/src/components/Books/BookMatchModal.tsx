import { useCallback } from 'react';
import { bookService, type BookDetails, type BookMatch } from '../../api/Books/bookService';
import { formatLength, isEbook } from '../../utils/bookProgress';
import CatalogMatchModal from './CatalogMatchModal';
import type { CatalogMatchOption } from './CatalogOptionList';

type BookOption = CatalogMatchOption & { match: BookMatch };

const optionFor = (match: BookMatch): BookOption => ({
    key: `${match.providerId}:${match.region ?? ''}:${match.externalId}`,
    title: match.subtitle ? `${match.title}: ${match.subtitle}` : match.title,
    lines: [
        match.authors,
        match.narrators && `Narrated by ${match.narrators}`,
        [match.providerName, match.year, match.lengthSeconds && formatLength(match.lengthSeconds)].filter(Boolean).join(' · '),
    ].flatMap(line => (line ? [line] : [])),
    coverUrl: match.coverUrl,
    match,
});

export default function BookMatchModal({ book, serverId, onClose, onMatched }: { book: BookDetails; serverId?: string; onClose: () => void; onMatched: () => void }) {
    const { id } = book;
    const search = useCallback(async (title: string, author: string) => {
        const found = await bookService.findMatches(id, title, author, serverId);
        return { options: found.matches.map(optionFor), unavailable: found.unavailable };
    }, [id, serverId]);

    return (
        <CatalogMatchModal<BookOption>
            intro="Pick the book this really is. Its details replace the ones found before, and later scans keep your choice."
            first={{ label: 'Title', value: book.title }}
            second={{ label: 'Author', value: book.people.find(person => person.isAuthor)?.name ?? '' }}
            squareCovers={!isEbook(book)}
            search={search}
            apply={async option => {
                await bookService.chooseMatch(id, option.match, serverId);
                onMatched();
            }}
            onClose={onClose}
        />
    );
}
