import type { AccountRequestApproval, ApprovalLimit, RequestApprovalMode, RequestApprovalRules } from '../../../api/Discovery/requestApprovalService';

export const MODE_TEXT: Record<RequestApprovalMode, { label: string; description: string }> = {
    Disabled: { label: 'Disabled', description: 'Adding a title to a watchlist never sends a request, whatever an account is set to.' },
    Manual: { label: 'Manual', description: 'Every request waits in the queue for you.' },
    Automatic: { label: 'Automatic', description: 'Every request is sent at once.' },
    Conditional: { label: 'Conditional', description: 'Requests that pass your rules are sent at once; the rest wait for you.' },
};

export const MODE_ORDER: RequestApprovalMode[] = ['Conditional', 'Manual', 'Automatic', 'Disabled'];

export const ACCOUNT_APPROVAL_TEXT: Record<AccountRequestApproval, string> = {
    ServerDefault: 'Server default',
    Conditional: 'Conditional',
    Manual: 'Manual',
    Automatic: 'Automatic',
};

export const ACCOUNT_APPROVAL_ORDER: AccountRequestApproval[] = ['ServerDefault', 'Conditional', 'Manual', 'Automatic'];

const REASON_LABELS: Record<string, string> = {
    REQUESTS_DISABLED: 'Requests off',
    MANUAL_APPROVAL_MODE: 'Manual approval',
    MOVIES_REQUIRE_APPROVAL: 'Movies need approval',
    SHOWS_REQUIRE_APPROVAL: 'Shows need approval',
    EBOOKS_REQUIRE_APPROVAL: 'E-books need approval',
    AUDIOBOOKS_REQUIRE_APPROVAL: 'Audiobooks need approval',
    COMICS_REQUIRE_APPROVAL: 'Comics need approval',
    WEEKLY_LIMIT_REACHED: 'Weekly limit',
    COULD_NOT_SEND: 'Couldn’t be sent',
    METADATA_UNAVAILABLE: 'No TMDB details',
    METADATA_INCOMPLETE: 'Incomplete details',
    METADATA_INCONSISTENT: 'Details disagree',
    SERIES_TYPE_REQUIRES_APPROVAL: 'Programme type',
    GENRE_REQUIRES_APPROVAL: 'Genre',
    STATUS_REQUIRES_APPROVAL: 'Status',
    EPISODE_LIMIT_EXCEEDED: 'Too many episodes',
    SEASON_LIMIT_EXCEEDED: 'Too many seasons',
    EPISODES_PER_SEASON_LIMIT_EXCEEDED: 'Long seasons',
};

export function reasonLabel(code: string): string {
    return REASON_LABELS[code] ?? code;
}

export function sizeSummary(missingEpisodes: number | null | undefined, missingSeasons: number | null | undefined): string | null {
    if (missingEpisodes == null || missingSeasons == null) return null;
    const episodes = `${missingEpisodes} episode${missingEpisodes === 1 ? '' : 's'}`;
    const seasons = `${missingSeasons} season${missingSeasons === 1 ? '' : 's'}`;
    return `${episodes} in ${seasons}`;
}

export function onOff(value: boolean): string {
    return value ? 'On' : 'Off';
}

export function limitText(limit: ApprovalLimit): string {
    return limit.enabled ? String(limit.value) : 'Off';
}

export function sameLimit(a: ApprovalLimit, b: ApprovalLimit): boolean {
    return a.enabled === b.enabled && a.value === b.value;
}

function sameOptionalLimit(a: ApprovalLimit | undefined, b: ApprovalLimit | undefined): boolean {
    return a && b ? sameLimit(a, b) : a === b;
}

function sameSet<T>(a: T[], b: T[]): boolean {
    return a.length === b.length && a.every(x => b.includes(x));
}

export function sameRules(a: RequestApprovalRules, b: RequestApprovalRules): boolean {
    return a.autoApproveMovies === b.autoApproveMovies
        && a.autoApproveShows === b.autoApproveShows
        && a.autoApproveEBooks === b.autoApproveEBooks
        && a.autoApproveAudiobooks === b.autoApproveAudiobooks
        && a.autoApproveComics === b.autoApproveComics
        && a.approveNextInSeries === b.approveNextInSeries
        && a.approveKnownAuthors === b.approveKnownAuthors
        && a.approveKnownComics === b.approveKnownComics
        && sameOptionalLimit(a.maxReadingRequestsPerWeek, b.maxReadingRequestsPerWeek)
        && sameLimit(a.maxMissingEpisodes, b.maxMissingEpisodes)
        && sameLimit(a.maxMissingSeasons, b.maxMissingSeasons)
        && sameLimit(a.maxEpisodesPerSeason, b.maxEpisodesPerSeason)
        && a.includeSpecials === b.includeSpecials
        && a.countExistingEpisodes === b.countExistingEpisodes
        && a.countQueuedEpisodes === b.countQueuedEpisodes
        && a.requireApprovalForIncompleteMetadata === b.requireApprovalForIncompleteMetadata
        && sameSet(a.manualSeriesTypes, b.manualSeriesTypes)
        && sameSet(a.manualGenreIds, b.manualGenreIds)
        && sameSet(a.manualStatuses, b.manualStatuses);
}

export function copyRules(rules: RequestApprovalRules): RequestApprovalRules {
    return {
        ...rules,
        ...(rules.maxReadingRequestsPerWeek && { maxReadingRequestsPerWeek: { ...rules.maxReadingRequestsPerWeek } }),
        maxMissingEpisodes: { ...rules.maxMissingEpisodes },
        maxMissingSeasons: { ...rules.maxMissingSeasons },
        maxEpisodesPerSeason: { ...rules.maxEpisodesPerSeason },
        manualSeriesTypes: [...rules.manualSeriesTypes],
        manualGenreIds: [...rules.manualGenreIds],
        manualStatuses: [...rules.manualStatuses],
    };
}
