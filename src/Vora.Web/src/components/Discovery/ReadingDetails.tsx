import { useEffect, useState } from 'react';
import { useNavigate, useParams } from 'react-router-dom';
import { discoveryService, type DiscoveryItemDetails } from '../../api/Discovery/discoveryService';
import { readingRequestService, type ReadingRequestOutcome, type ReadingRequestType, type ReadingType, type RequestableTitle } from '../../api/Discovery/readingRequestService';
import { watchlistService } from '../../api/Watchlist/watchlistService';
import { useDialog } from '../../dialogs';
import { resolveReason } from '../../utils/apiError';
import { discoveryTarget, readingPath } from '../../utils/discoveryNavigation';
import { discoveryLibraryStatus } from '../../utils/discoveryLibraryStatus';
import { formatRuntime } from '../../utils/formatRuntime';
import { wantedLabel } from '../Books/wantedBook';
import { BookmarkIcon } from '../Client/Primitives/ActionIcons';
import Button from '../Client/Primitives/Button';
import { buttonClass } from '../Client/Primitives/controlClasses';
import DetailHero, { HeroChip, HeroCredits, HeroIconButton } from '../Client/Primitives/DetailHero';
import EmptyState from '../Client/Primitives/EmptyState';
import RequestTitleModal from './RequestTitleModal';
import { requestOutcomeText } from './readingRequestText';

const KIND: Record<ReadingType, string> = { EBook: 'Book', Audiobook: 'Audiobook', Comic: 'Comic' };

interface Loaded {
    key: string;
    details?: DiscoveryItemDetails;
    problem?: string;
}

/** A book, audiobook or comic found in Discover: what it is, Want to Read, and asking for it. */
export default function ReadingDetails({ type }: { type: ReadingType }) {
    const { serverId, providerId = '', externalId = '' } = useParams<{ serverId?: string; providerId: string; externalId: string }>();
    const navigate = useNavigate();
    const dialog = useDialog();
    const [loaded, setLoaded] = useState<Loaded | null>(null);
    const [isWanted, setIsWanted] = useState(false);
    const [requestTypes, setRequestTypes] = useState<ReadingRequestType[]>([]);
    const [asking, setAsking] = useState<RequestableTitle | null>(null);
    const [isLooking, setIsLooking] = useState(false);
    const [note, setNote] = useState<{ text: string; offersSearch?: boolean } | null>(null);

    const key = `${serverId ?? ''}|${providerId}|${type}|${externalId}`;
    const prefix = serverId ? `/server/${serverId}` : '';
    const keepsWanted = type !== 'Comic';

    useEffect(() => {
        let cancelled = false;
        discoveryService.getItemDetails(providerId, type, externalId, serverId)
            .then(details => { if (!cancelled) setLoaded({ key, details }); })
            .catch(error => { if (!cancelled) setLoaded({ key, problem: resolveReason(error) ?? 'It may have been taken off the list it came from.' }); });
        readingRequestService.getTypes(serverId).then(types => { if (!cancelled) setRequestTypes(types); });
        if (keepsWanted) {
            watchlistService.check({ externalId, providerId }, serverId)
                .then(wanted => { if (!cancelled) setIsWanted(wanted); })
                .catch(error => console.error('Failed to check the watchlist', error));
        }
        return () => { cancelled = true; };
    }, [key, providerId, type, externalId, serverId, keepsWanted]);

    const details = loaded?.key === key ? loaded.details : undefined;
    if (loaded?.key !== key) return <div className="vora-skeleton h-[70vh] min-h-[540px]" role="status" aria-label="Loading" />;
    if (!details) return <EmptyState title="This page didn’t load" description={loaded.problem ?? 'Try again in a moment.'} />;

    const authors = details.authors ?? [];
    const authorNames = authors.map(author => author.name).join(', ');
    const requestType = requestTypes.find(known => known.type === type);
    const isRequested = discoveryLibraryStatus(false, details.requestStatus) === 'requested';
    const canRequest = !!requestType && !details.mediaItemId && !isRequested;
    const length = formatRuntime(details.runtimeMinutes);

    const toggleWanted = async () => {
        try {
            setIsWanted(await watchlistService.toggle({ externalId, providerId }, { type, title: details.title, author: authorNames || undefined, posterUrl: details.posterUrl }, serverId));
        } catch (error) {
            console.error('Failed to change the watchlist', error);
            await dialog.alert({ title: 'Could not save that', message: 'Please try again.', tone: 'danger' });
        }
    };

    const findToRequest = async () => {
        setIsLooking(true);
        setNote(null);
        try {
            const match = await readingRequestService.match(type, details.title, authors[0]?.name, serverId);
            if (match.title) setAsking(match.title);
            else setNote({ text: match.message ?? 'The request server has no title by this name. It may be listed a little differently there.', offersSearch: !match.message });
        } catch (error) {
            setNote({ text: resolveReason(error) ?? 'The request server didn’t answer. Try again in a moment.' });
        } finally {
            setIsLooking(false);
        }
    };

    const handleRequested = (outcome: ReadingRequestOutcome) => {
        setAsking(null);
        setNote({ text: requestOutcomeText(details.title, outcome) });
        setLoaded({ key, details: { ...details, requestStatus: outcome.requestStatus } });
    };

    return (
        <div className="min-h-full pb-20">
            <DetailHero
                backdropSrc={details.backgroundUrl || details.posterUrl}
                softBackdrop={!details.backgroundUrl}
                transitionKey={key}
                posterSrc={details.posterUrl}
                posterShape={type === 'Audiobook' ? 'square' : 'poster'}
                eyebrow={[KIND[type], details.year].filter(Boolean).join(' · ')}
                title={details.title}
                subtitle={details.seriesName && (details.seriesNumber ? `${details.seriesName}, book ${details.seriesNumber}` : details.seriesName)}
                chips={
                    <>
                        {length && <HeroChip>{length}</HeroChip>}
                        {!!details.pageCount && <HeroChip>{`${details.pageCount} pages`}</HeroChip>}
                        {!!details.rating && <HeroChip>{`${details.rating.toFixed(1)} / 10 on ${details.sourceName}`}</HeroChip>}
                        {details.mediaItemId && <HeroChip tone="accent">In your library</HeroChip>}
                        {!details.mediaItemId && details.otherEditionId && <HeroChip>{type === 'EBook' ? 'Audiobook in your library' : 'E-book in your library'}</HeroChip>}
                        {!details.mediaItemId && isRequested && <HeroChip>{details.requestStatus === 'Pending' ? 'Request pending' : 'Requested'}</HeroChip>}
                    </>
                }
                credits={
                    <HeroCredits
                        genres={details.genres}
                        others={[
                            {
                                label: 'By',
                                value: authors.length > 0 && authors.map((author, index) => (
                                    <span key={`${author.name}-${index}`}>
                                        {index > 0 && ', '}
                                        {author.externalId
                                            ? <Button type="button" variant="link" size="sm" className="-mx-1.5" onClick={() => navigate(`${prefix}/discovery/${providerId}/actor/${encodeURIComponent(author.externalId ?? '')}`)}>{author.name}</Button>
                                            : author.name}
                                    </span>
                                )),
                            },
                            { label: 'Read by', value: details.narrators?.join(', ') },
                        ]}
                    />
                }
                actions={
                    <>
                        {details.mediaItemId && (
                            <Button type="button" variant="primary" size="lg" onClick={() => navigate(discoveryTarget(details, serverId))}>Open in your library</Button>
                        )}
                        {!details.mediaItemId && details.otherEditionId && (
                            <Button type="button" variant="secondary" size="lg" onClick={() => navigate(readingPath(type, details.otherEditionId ?? '', serverId))}>
                                {type === 'EBook' ? 'Open the audiobook' : 'Open the e-book'}
                            </Button>
                        )}
                        {canRequest && (
                            <Button type="button" variant="primary" size="lg" disabled={isLooking} onClick={() => { void findToRequest(); }}>{isLooking ? 'Looking it up…' : 'Request'}</Button>
                        )}
                        {keepsWanted && (
                            <HeroIconButton label={wantedLabel(type, isWanted)} active={isWanted} onClick={() => { void toggleWanted(); }}>
                                <BookmarkIcon size={20} filled={isWanted} />
                            </HeroIconButton>
                        )}
                        {details.sourceUrl && (
                            <a href={details.sourceUrl} target="_blank" rel="noopener noreferrer" className={buttonClass('secondary', 'lg')}>{type === 'Audiobook' && details.sourceName === 'LibriVox' ? 'Free on LibriVox' : `See it on ${details.sourceName}`}</a>
                        )}
                    </>
                }
                notice={note && (
                    <p role="status" className="m-0 mt-4 text-sm" style={{ color: 'var(--vora-text-secondary)' }}>
                        {note.text}
                        {note.offersSearch && (
                            <Button type="button" variant="link" size="sm" onClick={() => navigate(`${prefix}/discovery/books?${new URLSearchParams({ type, q: details.title })}`)}>Search for it</Button>
                        )}
                    </p>
                )}
                overview={details.overview}
            />
            {asking && requestType && (
                <RequestTitleModal
                    title={asking}
                    type={requestType}
                    serverId={serverId}
                    onClose={() => setAsking(null)}
                    onRequested={handleRequested}
                    onOpenInLibrary={id => navigate(readingPath(type, id, serverId))}
                />
            )}
        </div>
    );
}
