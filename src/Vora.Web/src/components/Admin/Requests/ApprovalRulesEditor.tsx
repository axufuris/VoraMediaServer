import { Fragment } from 'react';
import type { ApprovalChoice, ApprovalLimit, RequestApprovalRules, RequestApprovalSettings } from '../../../api/Discovery/requestApprovalService';
import ConnectionSwitch from '../ExternalConnections/ConnectionSwitch';
import HealthBadge from '../Primitives/HealthBadge';
import { limitText, onOff, sameLimit } from './approvalText';
import { TextField } from '../../Client/Primitives/Field';
import { CARD_COLUMNS } from '../Primitives/wideLayout';

interface ApprovalRulesEditorProps {
    idPrefix: string;
    rules: RequestApprovalRules;
    settings: RequestApprovalSettings;
    onChange: (rules: RequestApprovalRules) => void;
}

type ReadingKey = 'autoApproveEBooks' | 'autoApproveAudiobooks' | 'autoApproveComics';
type SwitchKey = 'autoApproveMovies' | 'autoApproveShows' | ReadingKey | 'approveNextInSeries' | 'approveKnownAuthors' | 'approveKnownComics' | 'includeSpecials' | 'countExistingEpisodes' | 'countQueuedEpisodes' | 'requireApprovalForIncompleteMetadata';
type LimitKey = 'maxMissingEpisodes' | 'maxMissingSeasons' | 'maxEpisodesPerSeason';

const READING: { key: ReadingKey; label: string }[] = [
    { key: 'autoApproveEBooks', label: 'Approve e-books automatically' },
    { key: 'autoApproveAudiobooks', label: 'Approve audiobooks automatically' },
    { key: 'autoApproveComics', label: 'Approve comics automatically' },
];

const LIMITS: { key: LimitKey; label: string; unit: string }[] = [
    { key: 'maxMissingEpisodes', label: 'Most missing episodes', unit: 'episodes' },
    { key: 'maxMissingSeasons', label: 'Most missing seasons', unit: 'seasons' },
    { key: 'maxEpisodesPerSeason', label: 'Most episodes in a season', unit: 'a season' },
];

function recommendedHint(matches: boolean, recommendedValue: string, reason: string | undefined): string {
    const lead = matches ? 'Recommended.' : `Recommended: ${recommendedValue}.`;
    return reason ? `${lead} ${reason}` : lead;
}

function Section({ title, description, children }: { title: string; description?: string; children: React.ReactNode }) {
    return (
        <section className="vora-card p-6 max-md:p-4">
            <h3 className="text-base font-semibold text-[var(--vora-text-primary)]">{title}</h3>
            {description && <p className="mt-1 text-sm text-[var(--vora-text-secondary)]">{description}</p>}
            <div className="mt-4">{children}</div>
        </section>
    );
}

function LimitField({ id, label, unit, limit, recommended, reason, onChange }: {
    id: string;
    label: string;
    unit: string;
    limit: ApprovalLimit;
    recommended: ApprovalLimit;
    reason?: string;
    onChange: (limit: ApprovalLimit) => void;
}) {
    return (
        <div className="space-y-2">
            <ConnectionSwitch
                id={id}
                label={label}
                description={recommendedHint(sameLimit(limit, recommended), limitText(recommended), reason)}
                checked={limit.enabled}
                onChange={enabled => onChange({ ...limit, enabled })}
            />
            {limit.enabled && (
                <label className="flex items-center gap-3 pl-3 text-sm text-[var(--vora-text-secondary)]">
                    <span>Hold requests over</span>
                    <TextField
                        type="number"
                        min={1}
                        max={10000}
                        value={limit.value}
                        onChange={e => onChange({ ...limit, value: Math.max(1, Math.min(10000, Number(e.target.value) || 1)) })}
                        fieldSize="sm" className="w-24 tabular-nums"
                        aria-label={`${label} limit`}
                    />
                    <span>{unit}</span>
                </label>
            )}
        </div>
    );
}

function ChoiceGrid({ idPrefix, choices, manual, onToggle }: {
    idPrefix: string;
    choices: ApprovalChoice[];
    manual: string[];
    onToggle: (key: string) => void;
}) {
    return (
        <div className="grid grid-cols-2 lg:grid-cols-3 gap-2 max-md:grid-cols-1">
            {choices.map(choice => {
                const isManual = manual.includes(choice.key);
                const differs = isManual !== choice.recommendedManual;
                return (
                    <button
                        key={choice.key}
                        id={`${idPrefix}-${choice.key}`}
                        type="button"
                        role="switch"
                        aria-checked={!isManual}
                        title={choice.reason ?? undefined}
                        onClick={() => onToggle(choice.key)}
                        className="vora-row-interactive vora-focus-fill flex cursor-pointer items-center justify-between gap-3 rounded-md border border-[var(--vora-border-subtle)] bg-[var(--vora-bg-sunken)] px-3 py-2 text-left"
                    >
                        <span className="min-w-0">
                            <span className="block truncate text-sm font-medium text-[var(--vora-text-primary)]">{choice.label}</span>
                            {differs && (
                                <span className="block text-[11px] text-[var(--vora-text-muted)]">
                                    Recommended: {choice.recommendedManual ? 'Manual' : 'Auto'}
                                </span>
                            )}
                        </span>
                        <HealthBadge tone={isManual ? 'warn' : 'ok'} showDot={false} className="shrink-0">
                            {isManual ? 'Manual' : 'Auto'}
                        </HealthBadge>
                    </button>
                );
            })}
        </div>
    );
}

function toggled<T>(list: T[], value: T): T[] {
    return list.includes(value) ? list.filter(x => x !== value) : [...list, value];
}

// The conditional rules, edited the same way for the server and for one account.
// Advanced settings start folded away.
export default function ApprovalRulesEditor({ idPrefix, rules, settings, onChange }: ApprovalRulesEditorProps) {
    const { recommended, recommendedReasons: reasons } = settings;
    const set = (change: Partial<RequestApprovalRules>) => onChange({ ...rules, ...change });

    const switchRow = (key: SwitchKey, label: string) => (
        <ConnectionSwitch
            id={`${idPrefix}-${key}`}
            label={label}
            description={recommendedHint(rules[key] === recommended[key], onOff(recommended[key] ?? false), reasons[key])}
            checked={rules[key] ?? false}
            onChange={value => set({ [key]: value })}
        />
    );

    const genreKeys = rules.manualGenreIds.map(String);

    return (
        <div className={CARD_COLUMNS}>
            <Section title="What goes straight through" description="Switch a kind off to send every request for it to the queue.">
                <div className="grid grid-cols-2 gap-3 max-md:grid-cols-1">
                    {switchRow('autoApproveMovies', 'Approve movies automatically')}
                    {switchRow('autoApproveShows', 'Approve TV shows automatically')}
                    {READING.filter(({ key }) => recommended[key] !== undefined).map(({ key, label }) => <Fragment key={key}>{switchRow(key, label)}</Fragment>)}
                </div>
            </Section>

            {recommended.maxReadingRequestsPerWeek && (
                <Section title="Books and comics" description="What to send even while its kind is switched off above, and how much one account may ask for.">
                    <div className="space-y-3">
                        {switchRow('approveNextInSeries', 'Approve the next book in a series being read')}
                        {switchRow('approveKnownAuthors', 'Approve books by authors in the library')}
                        {recommended.approveKnownComics !== undefined && switchRow('approveKnownComics', 'Approve more of a comic in the library')}
                        <LimitField
                            id={`${idPrefix}-maxReadingRequestsPerWeek`}
                            label="Most books and comics per account in 7 days"
                            unit="in 7 days"
                            limit={rules.maxReadingRequestsPerWeek ?? recommended.maxReadingRequestsPerWeek}
                            recommended={recommended.maxReadingRequestsPerWeek}
                            reason={reasons.maxReadingRequestsPerWeek}
                            onChange={value => set({ maxReadingRequestsPerWeek: value })}
                        />
                    </div>
                </Section>
            )}

            <Section title="Show size" description="A show over any limit you leave on waits for you. Counts are the episodes that would still need downloading.">
                <div className="space-y-3">
                    {LIMITS.map(limit => (
                        <LimitField
                            key={limit.key}
                            id={`${idPrefix}-${limit.key}`}
                            label={limit.label}
                            unit={limit.unit}
                            limit={rules[limit.key]}
                            recommended={recommended[limit.key]}
                            reason={reasons[limit.key]}
                            onChange={value => set({ [limit.key]: value })}
                        />
                    ))}
                    {switchRow('requireApprovalForIncompleteMetadata', 'Hold shows with missing or conflicting TMDB details')}
                </div>
            </Section>

            <Section title="Programme types" description={reasons.seriesTypes}>
                <ChoiceGrid
                    idPrefix={`${idPrefix}-type`}
                    choices={settings.seriesTypes}
                    manual={rules.manualSeriesTypes}
                    onToggle={key => set({ manualSeriesTypes: toggled(rules.manualSeriesTypes, key) })}
                />
            </Section>

            <Section title="Genres" description={reasons.genres}>
                <ChoiceGrid
                    idPrefix={`${idPrefix}-genre`}
                    choices={settings.genres}
                    manual={genreKeys}
                    onToggle={key => set({ manualGenreIds: toggled(rules.manualGenreIds, Number(key)) })}
                />
            </Section>

            <details className="vora-card group/advanced">
                <summary className="flex cursor-pointer list-none items-center justify-between gap-3 p-6 max-md:p-4 text-base font-semibold text-[var(--vora-text-primary)] [&::-webkit-details-marker]:hidden">
                    <span>
                        Advanced
                        <span className="mt-1 block text-sm font-normal text-[var(--vora-text-secondary)]">What counts towards a limit, and series status.</span>
                    </span>
                    <svg className="h-4 w-4 shrink-0 text-[var(--vora-text-muted)] transition-transform group-open/advanced:rotate-180" fill="none" stroke="currentColor" viewBox="0 0 24 24" aria-hidden="true">
                        <path strokeLinecap="round" strokeLinejoin="round" strokeWidth={2} d="M19 9l-7 7-7-7" />
                    </svg>
                </summary>
                <div className="space-y-5 px-6 pb-6 max-md:px-4 max-md:pb-4">
                    <div className="space-y-3">
                        {switchRow('includeSpecials', 'Count specials (season 0)')}
                        {switchRow('countExistingEpisodes', 'Count episodes Sonarr already has')}
                        {switchRow('countQueuedEpisodes', 'Count episodes Sonarr is downloading')}
                    </div>
                    <div>
                        <p className="mb-1 text-xs font-bold uppercase tracking-widest text-[var(--vora-text-muted)]">Series status</p>
                        <p className="mb-3 text-xs text-[var(--vora-text-muted)]">{reasons.statuses}</p>
                        <ChoiceGrid
                            idPrefix={`${idPrefix}-status`}
                            choices={settings.statuses}
                            manual={rules.manualStatuses}
                            onToggle={key => set({ manualStatuses: toggled(rules.manualStatuses, key) })}
                        />
                    </div>
                </div>
            </details>
        </div>
    );
}
