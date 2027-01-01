import { useEffect, useState, type FormEvent } from 'react';
import { useNavigate, useParams, useSearchParams } from 'react-router-dom';
import { readingRequestService, type ReadingRequestOutcome, type ReadingRequestType, type ReadingType, type RequestableTitle } from '../../../api/Discovery/readingRequestService';
import Button from '../../../components/Client/Primitives/Button';
import Chip from '../../../components/Client/Primitives/Chip';
import EmptyState from '../../../components/Client/Primitives/EmptyState';
import { TextField } from '../../../components/Client/Primitives/Field';
import MediaCard from '../../../components/Client/Primitives/MediaCard';
import MediaGrid from '../../../components/Client/Primitives/MediaGrid';
import PageHeader from '../../../components/Client/Primitives/PageHeader';
import { discoveryBadge } from '../../../components/Discovery/discoveryBadge';
import RequestTitleModal from '../../../components/Discovery/RequestTitleModal';
import { READING_TYPE_NAMES, requestOutcomeText } from '../../../components/Discovery/readingRequestText';
import { resolveReason } from '../../../utils/apiError';

interface Results {
    key: string;
    titles: RequestableTitle[];
    message?: string;
}

export default function BookRequestsPage() {
    const { serverId } = useParams<{ serverId?: string }>();
    const navigate = useNavigate();
    const [params, setParams] = useSearchParams();
    const [types, setTypes] = useState<ReadingRequestType[] | null>(null);
    const [results, setResults] = useState<Results | null>(null);
    const [selected, setSelected] = useState<RequestableTitle | null>(null);
    const [outcome, setOutcome] = useState<string | null>(null);

    const query = params.get('q') ?? '';
    const active = types?.find(t => t.type === params.get('type')) ?? types?.[0];
    const activeType = active?.type;
    const key = `${serverId ?? ''}|${activeType ?? ''}|${query}`;

    useEffect(() => {
        let cancelled = false;
        readingRequestService.getTypes(serverId).then(loaded => { if (!cancelled) setTypes(loaded); });
        return () => { cancelled = true; };
    }, [serverId]);

    useEffect(() => {
        if (!activeType || !query) return;
        let cancelled = false;
        readingRequestService.search(activeType, query, serverId)
            .then(found => { if (!cancelled) setResults({ key, titles: found.titles, message: found.message ?? undefined }); })
            .catch(error => { if (!cancelled) setResults({ key, titles: [], message: resolveReason(error) ?? 'The search didn’t work. Try again in a moment.' }); });
        return () => { cancelled = true; };
    }, [activeType, query, serverId, key]);

    const search = (event: FormEvent<HTMLFormElement>) => {
        event.preventDefault();
        const typed = String(new FormData(event.currentTarget).get('q') ?? '').trim();
        if (typed && activeType) setParams({ type: activeType, q: typed });
    };

    const pickType = (type: ReadingType) => setParams(query ? { type, q: query } : { type }, { replace: true });

    const handleRequested = (title: RequestableTitle, result: ReadingRequestOutcome) => {
        setSelected(null);
        setOutcome(requestOutcomeText(title.title, result));
        setResults(shown => shown && { ...shown, titles: shown.titles.map(t => t.externalId === title.externalId ? { ...t, requestStatus: result.requestStatus } : t) });
    };

    const shown = results?.key === key ? results : null;
    const isComic = activeType === 'Comic';

    return (
        <div className="min-h-full pb-20">
            <PageHeader title={isComic ? 'Request a comic' : 'Request a book'} subtitle="Search for something that isn’t in the library yet and ask for it." />
            <div className="px-8 max-md:px-4">
                {types?.length === 0 && (
                    <EmptyState title="Nothing to request here" description="This server isn’t set up to take requests for books or comics, or your account can’t make them." />
                )}
                {types && active && (
                    <>
                        {types.length > 1 && (
                            <div className="mb-4 flex flex-wrap gap-2" role="group" aria-label="What to request">
                                {types.map(({ type }) => (
                                    <Chip key={type} type="button" size="lg" selected={type === activeType} aria-pressed={type === activeType} onClick={() => pickType(type)}>
                                        {READING_TYPE_NAMES[type].plural}
                                    </Chip>
                                ))}
                            </div>
                        )}
                        <form key={query} onSubmit={search} className="mb-8 flex max-w-2xl gap-3">
                            <TextField name="q" type="search" defaultValue={query} aria-label={isComic ? 'Series title' : 'Title or author'} placeholder={isComic ? 'Series title' : 'Title or author'} autoFocus={!query} className="flex-1" />
                            <Button type="submit" variant="primary">Search</Button>
                        </form>
                        {outcome && <p role="status" className="mb-6 text-sm" style={{ color: 'var(--vora-text-secondary)' }}>{outcome}</p>}
                        {query && !shown && <p role="status" className="text-sm" style={{ color: 'var(--vora-text-muted)' }}>Searching…</p>}
                        {shown && shown.titles.length === 0 && (
                            <EmptyState title={shown.message ? 'The search didn’t work' : 'Nothing found'} description={shown.message ?? (isComic ? 'Try fewer words.' : 'Try fewer words, or the author’s name.')} />
                        )}
                        {shown && shown.titles.length > 0 && (
                            <MediaGrid>
                                {shown.titles.map(title => (
                                    <MediaCard
                                        key={title.externalId}
                                        fill
                                        title={title.title}
                                        captionLines={[title.author ?? title.publisher, title.year ? String(title.year) : undefined].filter(line => !!line).map(String)}
                                        imageUrl={title.coverUrl}
                                        imageFit="portrait"
                                        uncachedImage
                                        badge={discoveryBadge({ inLibrary: !!title.mediaItemId, requestStatus: title.requestStatus }, false)}
                                        onClick={() => setSelected(title)}
                                        navId={title.externalId}
                                    />
                                ))}
                            </MediaGrid>
                        )}
                        {selected && (
                            <RequestTitleModal
                                title={selected}
                                type={active}
                                serverId={serverId}
                                onClose={() => setSelected(null)}
                                onRequested={result => handleRequested(selected, result)}
                                onOpenInLibrary={id => navigate(`${serverId ? `/server/${serverId}` : ''}/${activeType === 'Comic' ? 'comic-series' : 'book'}/${id}`)}
                            />
                        )}
                    </>
                )}
            </div>
        </div>
    );
}
