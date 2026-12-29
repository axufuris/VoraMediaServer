import type { TaggedLiveTvSearchResult } from '../../api/Discovery/searchService';
import { liveTvChannelPart, liveTvResultKey, liveTvTitle, liveTvWhen } from '../../utils/liveTvSearchLabels';
import { secureImageUrl } from '../../utils/secureImageUrl';
import type { LiveTvSearchActions } from './useLiveTvSearchActions';

interface LiveTvSearchListProps {
    results: TaggedLiveTvSearchResult[];
    actions: LiveTvSearchActions;
    showServerLabels: boolean;
    title?: string;
}

export default function LiveTvSearchList({ results, actions, showServerLabels, title = 'Live TV' }: LiveTvSearchListProps) {
    return (
        <section aria-label={title}>
            <h2 className="m-0 mb-4 text-xl font-semibold" style={{ color: 'var(--vora-text-primary)' }}>{title}</h2>
            <ul className="m-0 flex list-none flex-col gap-2 p-0">
                {results.map(result => (
                    <LiveTvSearchRow key={liveTvResultKey(result)} result={result} actions={actions} showServerLabels={showServerLabels} />
                ))}
            </ul>
        </section>
    );
}

function LiveTvSearchRow({ result, actions, showServerLabels }: { result: TaggedLiveTvSearchResult; actions: LiveTvSearchActions; showServerLabels: boolean }) {
    const logo = secureImageUrl(result.channel.logoUrl);
    const title = liveTvTitle(result);
    const when = liveTvWhen(result);
    const onNow = result.match === 'Channel' ? result.program?.title : null;
    const channel = [liveTvChannelPart(result), showServerLabels ? result.serverName : null].filter(Boolean).join(' • ');
    const description = result.match === 'Program' ? result.program?.description : null;
    const scheduled = actions.isScheduled(result);
    const canRemind = actions.canRemind(result);
    const reminded = actions.hasReminder(result);

    return (
        <li
            className="vora-row-interactive flex cursor-pointer items-center gap-4 rounded-lg px-3 py-2 max-md:gap-3"
            onClick={() => (result.isLive ? actions.play(result) : actions.open(result))}
        >
            <div
                className="flex h-12 w-20 shrink-0 items-center justify-center overflow-hidden rounded-md max-md:h-10 max-md:w-16"
                style={{ background: 'var(--vora-bg-sunken)', border: '1px solid var(--vora-border-subtle)' }}
            >
                {logo ? (
                    <img src={logo} alt="" className="h-full w-full object-contain p-1" />
                ) : (
                    <span className="text-xs font-semibold" style={{ color: 'var(--vora-text-muted)' }}>{result.channel.channelNumber ?? 'TV'}</span>
                )}
            </div>

            <div className="flex min-w-0 flex-1 flex-col">
                <span className="truncate text-sm font-semibold" style={{ color: 'var(--vora-text-primary)' }}>{title}</span>
                <span className="truncate text-xs" style={{ color: 'var(--vora-text-muted)' }}>
                    <span style={{ color: result.isLive ? 'var(--vora-accent-text)' : undefined, fontWeight: result.isLive ? 600 : undefined }}>{when}</span>
                    {onNow ? ` • ${onNow}` : ''}
                    {channel ? ` • ${channel}` : ''}
                </span>
                {description && (
                    <span className="truncate text-xs" style={{ color: 'var(--vora-text-secondary)' }}>{description}</span>
                )}
            </div>

            <div className="flex shrink-0 items-center gap-2" onClick={e => e.stopPropagation()}>
                {result.isLive ? (
                    <button type="button" className="vora-button-primary vora-focus-fill cursor-pointer" onClick={() => actions.play(result)}>Play</button>
                ) : (
                    <>
                        {canRemind && (
                            <button
                                type="button"
                                className="vora-pill vora-focus-fill inline-flex cursor-pointer items-center rounded-full px-4 py-2 text-sm font-semibold"
                                data-active={reminded ? 'true' : undefined}
                                aria-pressed={reminded}
                                onClick={() => { void actions.toggleReminder(result); }}
                            >
                                {reminded ? 'Reminder set' : 'Remind me'}
                            </button>
                        )}
                        {scheduled ? (
                            <span className="vora-pill inline-flex items-center rounded-full px-4 py-2 text-sm font-semibold" data-active="true">Recording</span>
                        ) : actions.canRecord(result) ? (
                            <button type="button" className="vora-button-secondary vora-focus-fill cursor-pointer" onClick={() => actions.open(result)}>Record</button>
                        ) : null}
                    </>
                )}
            </div>
        </li>
    );
}
