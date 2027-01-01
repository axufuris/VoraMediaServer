import { useEffect, useState, type ReactNode } from 'react';
import { comicService, type ComicIssueItem, type ComicPerson, type ComicSeriesItem } from '../../api/Comics/comicService';
import type { Favorites } from '../../api/Favorites/favoriteService';
import { errorDetail } from '../../utils/apiError';
import EmptyState from '../Client/Primitives/EmptyState';
import SectionHeader from '../Client/Primitives/SectionHeader';
import { ComicIssueGrid } from './ComicIssues';
import ComicSeriesGrid from './ComicSeriesGrid';

interface FavoriteComicsProps {
    libraryId: string;
    favorites: Favorites;
    serverId?: string;
    version: number;
    onChanged: () => void;
    peopleGrid: (people: ComicPerson[]) => ReactNode;
}

interface Found {
    series: ComicSeriesItem[];
    issues: ComicIssueItem[];
    people: ComicPerson[];
}

const loadFavorites = async (libraryId: string, serverId?: string): Promise<Found> => {
    const [series, issues, people] = await Promise.all([
        comicService.getAllSeries({ libraryId, favorite: true }, serverId),
        comicService.getAllIssues({ libraryId, favorite: true }, serverId),
        comicService.getPeople(libraryId, serverId, true),
    ]);
    return { series, issues, people };
};

export default function FavoriteComics({ libraryId, favorites, serverId, version, onChanged, peopleGrid }: FavoriteComicsProps) {
    const [found, setFound] = useState<Found | null>(null);
    const [failure, setFailure] = useState<string | null>(null);

    useEffect(() => {
        let current = true;
        loadFavorites(libraryId, serverId)
            .then(loaded => {
                if (!current) return;
                setFound(loaded);
                setFailure(null);
            })
            .catch(error => { if (current) setFailure(errorDetail(error, "The server couldn't load your favorites")); });
        return () => { current = false; };
    }, [libraryId, serverId, version, favorites]);

    if (!found) return failure ? <EmptyState title="Couldn't load your favorites" description={failure} /> : <div className="vora-skeleton h-64 w-full" role="status" aria-label="Loading" />;

    const series = found.series.filter(entry => favorites.titles.includes(entry.id));
    const issues = found.issues.filter(issue => favorites.titles.includes(issue.id));
    const people = found.people.filter(person => favorites.people.includes(person.id));
    if (series.length + issues.length + people.length === 0) {
        return <EmptyState title="No favorites yet" description="Right-click a series, an issue or a creator and choose Add to favorites." />;
    }
    return (
        <div className="space-y-10">
            {series.length > 0 && (
                <section>
                    <SectionHeader title="Series" underline />
                    <ComicSeriesGrid series={series} serverId={serverId} onChanged={onChanged} />
                </section>
            )}
            {issues.length > 0 && (
                <section>
                    <SectionHeader title="Issues" underline />
                    <ComicIssueGrid issues={issues} serverId={serverId} onChanged={onChanged} namesSeries />
                </section>
            )}
            {people.length > 0 && (
                <section>
                    <SectionHeader title="Creators" underline />
                    {peopleGrid(people)}
                </section>
            )}
        </div>
    );
}
