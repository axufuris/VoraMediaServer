import { useEffect, useMemo, useState } from 'react';
import { searchService, type TaggedLiveTvSearchResult } from '../../../../api/Discovery/searchService';
import { serverVault } from '../../../../utils/serverVault';

export const GUIDE_SEARCH_MIN_LENGTH = 3;
const GUIDE_SEARCH_DELAY_MS = 300;

export interface GuideProgrammeSearch {
    programmes: TaggedLiveTvSearchResult[];
    channelIds: Set<string>;
    searching: boolean;
}

const NOTHING: TaggedLiveTvSearchResult[] = [];

export function guideSearchTerm(query: string): string | null {
    const term = query.trim();
    return term.length >= GUIDE_SEARCH_MIN_LENGTH ? term : null;
}

export function programmeChannelIds(programmes: TaggedLiveTvSearchResult[]): Set<string> {
    return new Set(programmes.map(r => r.channel.externalChannelId.toLowerCase()));
}

export function useGuideProgrammeSearch(query: string, serverId?: string): GuideProgrammeSearch {
    const term = guideSearchTerm(query);
    const [found, setFound] = useState<{ term: string; programmes: TaggedLiveTvSearchResult[] } | null>(null);

    useEffect(() => {
        if (!term) return;
        const server = serverId ? serverVault.getServer(serverId) : serverVault.getActiveServer();
        const origin = { serverId: server?.id ?? serverId ?? '', serverName: server?.name ?? '' };
        const controller = new AbortController();
        const timer = setTimeout(() => {
            searchService.searchLiveTv(term, origin, controller.signal)
                .then(results => setFound({ term, programmes: results.filter(r => r.match === 'Program') }))
                .catch(() => { if (!controller.signal.aborted) setFound({ term, programmes: NOTHING }); });
        }, GUIDE_SEARCH_DELAY_MS);
        return () => { clearTimeout(timer); controller.abort(); };
    }, [term, serverId]);

    const programmes = term && found?.term === term ? found.programmes : NOTHING;
    const channelIds = useMemo(() => programmeChannelIds(programmes), [programmes]);
    return { programmes, channelIds, searching: !!term && found?.term !== term };
}
