import { useCallback, useEffect, useState } from 'react';
import { useNavigate, useParams, useSearchParams } from 'react-router-dom';
import { readingStatsService, type FinishedTitle, type ReadingStats } from '../../../api/Books/readingStatsService';
import Button from '../../../components/Client/Primitives/Button';
import Chip from '../../../components/Client/Primitives/Chip';
import EmptyState from '../../../components/Client/Primitives/EmptyState';
import MediaCard from '../../../components/Client/Primitives/MediaCard';
import MediaGrid from '../../../components/Client/Primitives/MediaGrid';
import ReadingChart from '../../../components/ReadingStats/ReadingChart';
import ReadingRanking from '../../../components/ReadingStats/ReadingRanking';
import { listeningHours } from '../../../components/ReadingStats/readingPeriods';
import { useSignalREvent } from '../../../hooks/useSignalREvent';
import { errorDetail } from '../../../utils/apiError';
import { coverShape } from '../../../utils/bookProgress';
import { formatDate } from '../../../utils/serverTime';

const ALL_TIME = 'all';

const readYear = (value: string | null): number | null | undefined => {
    if (value === ALL_TIME) return null;
    const year = Number(value);
    return Number.isInteger(year) && year > 1900 && year < 3000 ? year : undefined;
};

async function loadStats(picked: number | null | undefined, serverId?: string): Promise<ReadingStats> {
    if (picked !== undefined) return readingStatsService.get(picked, serverId);
    const latest = await readingStatsService.get(new Date().getFullYear(), serverId);
    return latest.totalTitles === 0 && latest.years.length > 0 ? readingStatsService.get(latest.years[0], serverId) : latest;
}

function Total({ label, value }: { label: string; value: string }) {
    return (
        <div className="rounded-[var(--vora-shape-panel)] border border-[var(--vora-border-subtle)] bg-[var(--vora-bg-surface)] p-5 max-md:p-4">
            <dt className="text-sm text-[var(--vora-text-muted)]">{label}</dt>
            <dd className="m-0 mt-2 text-3xl font-semibold leading-none tabular-nums text-[var(--vora-text-primary)] max-md:text-2xl">{value}</dd>
        </div>
    );
}

export default function ReadingStatsPage() {
    const { serverId } = useParams<{ serverId?: string }>();
    const navigate = useNavigate();
    const [params, setParams] = useSearchParams();
    const picked = readYear(params.get('year'));
    const [stats, setStats] = useState<ReadingStats | null>(null);
    const year = picked === undefined ? stats?.year ?? new Date().getFullYear() : picked;
    const [failure, setFailure] = useState<string | null>(null);
    const [version, setVersion] = useState(0);
    const reload = useCallback(() => setVersion(count => count + 1), []);
    useSignalREvent('ReadingStateChanged', reload);

    useEffect(() => {
        let current = true;
        loadStats(picked, serverId)
            .then(found => {
                if (!current) return;
                setStats(found);
                setFailure(null);
            })
            .catch(error => { if (current) setFailure(errorDetail(error, "Couldn't load the reading stats")); });
        return () => { current = false; };
    }, [picked, serverId, version]);

    const choose = (next: number | null) => setParams({ year: next === null ? ALL_TIME : String(next) }, { replace: true });
    const open = (title: FinishedTitle) => navigate(`${serverId ? `/server/${serverId}` : ''}/${title.kind === 'Comic' ? 'comic' : 'book'}/${title.mediaItemId}`);
    const years = [...new Set([new Date().getFullYear(), ...(year === null ? [] : [year]), ...(stats?.years ?? [])])].sort((one, other) => other - one);

    return (
        <div className="min-h-full p-8 pb-20 pt-12 text-[var(--vora-text-secondary)] max-md:p-4 max-md:pb-20 max-md:pt-6">
            <h1 className="m-0 mb-5 text-3xl font-bold text-[var(--vora-text-primary)] max-md:text-2xl">Reading stats</h1>
            {failure ? (
                <EmptyState title="Couldn't load the reading stats" description={failure} action={<Button type="button" onClick={reload}>Try again</Button>} />
            ) : stats === null ? (
                <div className="vora-skeleton h-56" aria-hidden="true" />
            ) : (
                <>
                    <div className="mb-8 flex flex-wrap gap-2" role="group" aria-label="Year">
                        {years.map(each => <Chip key={each} type="button" selected={each === year} aria-pressed={each === year} onClick={() => choose(each)}>{each}</Chip>)}
                        <Chip type="button" selected={year === null} aria-pressed={year === null} onClick={() => choose(null)}>All time</Chip>
                    </div>
                    {stats.totalTitles === 0 ? (
                        <EmptyState title={year === null ? 'Nothing finished yet' : `Nothing finished in ${year}`} description="Books, audiobooks and comics are counted here on the day you finish them." />
                    ) : (
                        <div className="flex flex-col gap-8">
                            <dl className="m-0 grid grid-cols-[repeat(auto-fit,minmax(8rem,1fr))] gap-4 max-md:grid-cols-2 max-md:gap-3">
                                {stats.books > 0 && <Total label="Books read" value={stats.books.toLocaleString()} />}
                                {stats.audiobooks > 0 && <Total label="Audiobooks" value={stats.audiobooks.toLocaleString()} />}
                                {stats.comics > 0 && <Total label="Comics read" value={stats.comics.toLocaleString()} />}
                                {stats.audiobookSeconds > 0 && <Total label="Hours listened" value={listeningHours(stats.audiobookSeconds)} />}
                                {stats.pages > 0 && <Total label="Pages read" value={stats.pages.toLocaleString()} />}
                            </dl>
                            {stats.pages > 0 && <p className="-mt-5 mb-0 text-xs text-[var(--vora-text-muted)]">Pages are added up from the titles whose page count is known.</p>}
                            <section className="rounded-[var(--vora-shape-panel)] border border-[var(--vora-border-subtle)] bg-[var(--vora-bg-surface)] p-5">
                                <h2 className="m-0 mb-4 text-base font-semibold text-[var(--vora-text-primary)]">{year === null ? 'Finished each year' : `Finished each month of ${year}`}</h2>
                                <ReadingChart periods={stats.periods} />
                            </section>
                            <div className="grid grid-cols-[repeat(auto-fit,minmax(16rem,1fr))] gap-4">
                                <ReadingRanking title="Most read authors" entries={stats.authors} />
                                <ReadingRanking title="Most read genres" entries={stats.genres} />
                                <ReadingRanking title="Most read comic series" entries={stats.comicSeries} />
                            </div>
                            <section>
                                <h2 className="m-0 mb-4 text-xl font-semibold text-[var(--vora-text-primary)]">{year === null ? 'Finished titles' : `Finished in ${year}`}</h2>
                                <MediaGrid size="sm">
                                    {stats.titles.map(title => (
                                        <MediaCard
                                            key={title.id}
                                            title={title.title}
                                            captionLines={[formatDate(title.finishedAt, { day: 'numeric', month: 'short', year: 'numeric' })]}
                                            imageUrl={title.coverUrl}
                                            shape={coverShape(title.kind)}
                                            size="sm"
                                            fill
                                            navId={title.id}
                                            onClick={() => open(title)}
                                        />
                                    ))}
                                </MediaGrid>
                                {stats.totalTitles > stats.titles.length && (
                                    <p className="mt-4 text-sm text-[var(--vora-text-muted)]">{`The latest ${stats.titles.length} of ${stats.totalTitles.toLocaleString()} are shown.`}</p>
                                )}
                            </section>
                        </div>
                    )}
                    {stats.withoutDate > 0 && (
                        <p className="mt-6 text-sm text-[var(--vora-text-muted)]">
                            {`${stats.withoutDate.toLocaleString()} more ${stats.withoutDate === 1 ? 'title is' : 'titles are'} marked as read without a date, so ${stats.withoutDate === 1 ? "it isn't" : "they aren't"} counted.`}
                        </p>
                    )}
                </>
            )}
        </div>
    );
}
