import { useEffect, useState } from 'react';
import { bookService, type BookFormat, type BookListItem, type BookPerson, type BookSeries } from '../../api/Books/bookService';
import type { Favorites } from '../../api/Favorites/favoriteService';
import { errorDetail } from '../../utils/apiError';
import EmptyState from '../Client/Primitives/EmptyState';
import SectionHeader from '../Client/Primitives/SectionHeader';
import BookGrid from './BookGrid';
import { BookPeopleGrid, BookSeriesGrid } from './BookGroupGrids';

interface FavoriteBooksProps {
    libraryId: string;
    format: BookFormat;
    favorites: Favorites;
    serverId?: string;
    version: number;
    onChanged: () => void;
    onOpenSeries: (id: string, name: string) => void;
    onOpenPerson: (id: string, name: string) => void;
}

interface Found {
    books: BookListItem[];
    series: BookSeries[];
    people: BookPerson[];
}

const loadFavorites = async (libraryId: string, format: BookFormat, serverId?: string): Promise<Found> => {
    const [books, series, authors, narrators] = await Promise.all([
        bookService.getAllBooks({ libraryId, favorite: true }, serverId),
        bookService.getSeries(libraryId, serverId, true),
        bookService.getPeople(libraryId, 'Author', serverId, true),
        format === 'Audiobook' ? bookService.getPeople(libraryId, 'Narrator', serverId, true) : [],
    ]);
    const people = new Map([...narrators, ...authors].map(person => [person.id, person]));
    return { books: books.items, series, people: [...people.values()].sort((a, b) => a.name.localeCompare(b.name)) };
};

export default function FavoriteBooks({ libraryId, format, favorites, serverId, version, onChanged, onOpenSeries, onOpenPerson }: FavoriteBooksProps) {
    const [found, setFound] = useState<Found | null>(null);
    const [failure, setFailure] = useState<string | null>(null);

    useEffect(() => {
        let current = true;
        loadFavorites(libraryId, format, serverId)
            .then(loaded => {
                if (!current) return;
                setFound(loaded);
                setFailure(null);
            })
            .catch(error => { if (current) setFailure(errorDetail(error, "The server couldn't load your favorites")); });
        return () => { current = false; };
    }, [libraryId, format, serverId, version, favorites]);

    if (!found) return failure ? <EmptyState title="Couldn't load your favorites" description={failure} /> : <div className="vora-skeleton h-64 w-full" role="status" aria-label="Loading" />;

    const books = found.books.filter(book => favorites.titles.includes(book.id));
    const series = found.series.filter(entry => favorites.series.includes(entry.id));
    const people = found.people.filter(person => favorites.people.includes(person.id));
    if (books.length + series.length + people.length === 0) {
        return <EmptyState title="No favorites yet" description="Right-click a book, a series or a person and choose Add to favorites." />;
    }
    return (
        <div className="space-y-10">
            {books.length > 0 && (
                <section>
                    <SectionHeader title="Books" underline />
                    <BookGrid books={books} serverId={serverId} onChanged={onChanged} />
                </section>
            )}
            {series.length > 0 && (
                <section>
                    <SectionHeader title="Series" underline />
                    <BookSeriesGrid series={series} format={format} serverId={serverId} onOpen={onOpenSeries} />
                </section>
            )}
            {people.length > 0 && (
                <section>
                    <SectionHeader title={format === 'EBook' ? 'Authors' : 'Authors and narrators'} underline />
                    <BookPeopleGrid people={people} serverId={serverId} onOpen={onOpenPerson} />
                </section>
            )}
        </div>
    );
}
