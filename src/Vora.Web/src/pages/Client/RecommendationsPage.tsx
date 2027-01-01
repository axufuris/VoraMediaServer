import { useEffect, useState } from 'react';
import { useNavigate, useParams } from 'react-router-dom';
import { recommendationService, type RecommendationListVM } from '../../api/Discovery/recommendationService';
import { musicService, type GeneratedMixSummaryVM } from '../../api/Music/musicService';
import { HomeReadingForYou } from '../../components/Books/ReadingForYou';
import RecommendationRow from '../../components/Media/RecommendationRow';
import EmptyState from '../../components/Client/Primitives/EmptyState';
import { MadeForYouRow } from './Audio/Music/MixRow';
import { useUnpinnedLibraryIds } from '../../layouts/sidebarItems';

function AsyncProviderBlock({ providerId, serverId, excludeLibraryIds }: { providerId: string, serverId?: string, excludeLibraryIds: string[] }) {
    const [lists, setLists] = useState<RecommendationListVM[]>([]);
    const [loading, setLoading] = useState(true);

    useEffect(() => {
        let current = true;
        recommendationService.getGlobalRecommendations(providerId, serverId, excludeLibraryIds)
            .then(data => {
                if (current) setLists(data);
            })
            .catch(console.error)
            .finally(() => {
                if (current) setLoading(false);
            });
        return () => { current = false; };
    }, [providerId, serverId, excludeLibraryIds]);

    if (loading) {
        return (
            <div className="mb-8 px-8 max-md:px-4">
                <div className="vora-skeleton mb-4 h-6 w-48" />
                <div className="flex gap-4 overflow-hidden">
                    {Array.from({ length: 6 }, (_, i) => <div key={i} className="vora-skeleton h-72 w-48 flex-none" />)}
                </div>
            </div>
        );
    }

    if (lists.length === 0) return null;

    return (
        <>
            {[...lists].sort((a, b) => a.weight - b.weight).map((list, index) => (
                <RecommendationRow key={`${providerId}-${index}`} list={list} serverId={serverId} />
            ))}
        </>
    );
}

export default function RecommendationsPage() {
    const { serverId } = useParams<{ serverId?: string }>();
    const navigate = useNavigate();
    const [providers, setProviders] = useState<string[]>([]);
    const [loadingProviders, setLoadingProviders] = useState(true);
    const [mixes, setMixes] = useState<GeneratedMixSummaryVM[]>([]);
    const [loadingMixes, setLoadingMixes] = useState(true);
    const excludeLibraryIds = useUnpinnedLibraryIds(serverId);

    useEffect(() => {
        recommendationService.getProviders(serverId)
            .then(setProviders)
            .catch(console.error)
            .finally(() => setLoadingProviders(false));
    }, [serverId]);

    useEffect(() => {
        musicService.getMixes(serverId)
            .then(setMixes)
            .catch(() => setMixes([]))
            .finally(() => setLoadingMixes(false));
    }, [serverId]);

    const openMix = (mix: GeneratedMixSummaryVM) =>
        navigate(serverId ? `/server/${serverId}/music?mix=${mix.id}` : `/music?mix=${mix.id}`);

    return (
        <div className="min-h-full pb-20">
            <div className="space-y-10 pt-2">
                {loadingProviders || excludeLibraryIds === null || (providers.length === 0 && loadingMixes) ? (
                    <div className="px-8 max-md:px-4">
                        <div className="vora-skeleton mb-4 h-6 w-48" />
                        <div className="vora-skeleton h-72 w-full" />
                    </div>
                ) : providers.length === 0 && mixes.length === 0 ? (
                    <EmptyState
                        title="No recommendation engines enabled"
                        description="Ask your server admin to enable a recommendation provider in the admin Plugins page."
                        icon={(
                            <svg width="40" height="40" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.5">
                                <path d="M11.05 3.72a1 1 0 011.9 0l2 5.27 5.62.4a1 1 0 01.57 1.76l-4.31 3.65 1.34 5.48a1 1 0 01-1.5 1.1L12 18.62l-4.67 2.76a1 1 0 01-1.5-1.1l1.34-5.48-4.31-3.65a1 1 0 01.57-1.76l5.62-.4 2-5.27z" />
                            </svg>
                        )}
                    />
                ) : (
                    <>
                        {[...providers].sort((a, b) => {
                            if (a === 'openai_recommendations') return -1;
                            if (b === 'openai_recommendations') return 1;
                            return 0;
                        }).map(providerId => (
                            <AsyncProviderBlock key={providerId} providerId={providerId} serverId={serverId} excludeLibraryIds={excludeLibraryIds} />
                        ))}
                        <HomeReadingForYou serverId={serverId} excludeLibraryIds={excludeLibraryIds} />
                        <MadeForYouRow mixes={mixes} onOpen={openMix} />
                    </>
                )}
            </div>
        </div>
    );
}
