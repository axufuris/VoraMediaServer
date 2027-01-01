import { useCallback } from 'react';
import { comicService, type ComicMatch, type ComicRun, type ComicSeriesDetails } from '../../api/Comics/comicService';
import { issueCount } from '../../utils/comicLabels';
import CatalogMatchModal from '../Books/CatalogMatchModal';
import type { CatalogMatchOption } from '../Books/CatalogOptionList';

type ComicOption = CatalogMatchOption & { match: ComicMatch };

const optionFor = (match: ComicMatch): ComicOption => ({
    key: `${match.providerId}:${match.externalId}`,
    title: match.startYear ? `${match.name} (${match.startYear})` : match.name,
    lines: [
        [match.publisher, match.seriesType].filter(Boolean).join(' · '),
        [match.providerName, match.issues && issueCount(match.issues)].filter(Boolean).join(' · '),
    ].filter(line => line !== ''),
    coverUrl: match.coverUrl,
    match,
});

interface ComicMatchModalProps {
    series: ComicSeriesDetails;
    run: ComicRun;
    serverId?: string;
    onClose: () => void;
    onMatched: () => void;
}

export default function ComicMatchModal({ series, run, serverId, onClose, onMatched }: ComicMatchModalProps) {
    const search = useCallback(async (name: string, year: string) => {
        const found = await comicService.findMatches(run.id, name, year, serverId);
        return { options: found.matches.map(optionFor), unavailable: found.unavailable };
    }, [run.id, serverId]);
    const year = run.startYear ?? series.startYear;

    return (
        <CatalogMatchModal<ComicOption>
            intro={`Pick what ${series.runs.length > 1 ? run.title : 'this series'} really is. Its details and those of its issues replace the ones found before, and later scans keep your choice.`}
            first={{ label: 'Series', value: series.title }}
            second={{ label: 'Year', value: year ? `${year}` : '', numeric: true }}
            search={search}
            apply={async option => {
                await comicService.chooseMatch(run.id, option.match, serverId);
                onMatched();
            }}
            onClose={onClose}
        />
    );
}
