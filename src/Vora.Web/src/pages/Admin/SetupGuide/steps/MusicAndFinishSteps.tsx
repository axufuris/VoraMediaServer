import { Link } from 'react-router-dom';
import { resolveAdminPath } from '../../../../components/Admin/Shell/adminNavData';
import type { PluginVM } from '../../../../api/System/pluginAdminService';
import HealthBadge from '../../../../components/Admin/Primitives/HealthBadge';
import { PLUGIN_FIELDS, findPlugin, type SetupStepProps } from '../setupContext';
import SetupPluginCard from '../SetupPluginCard';
import SetupAiCard from '../SetupAiCard';
import { CardHeading, Hint, SetupCard, StepHeading, WhyNote, textLinkClass } from '../SetupParts';
import { stepOutcome } from '../setupSummary';
import SwitchRow from '../../../../components/Admin/Primitives/SwitchRow';

function BuiltInSource({ plugin, title, subtitle }: { plugin?: PluginVM; title: string; subtitle: string }) {
    if (!plugin) return null;
    return (
        <SetupCard>
            <CardHeading title={title} subtitle={subtitle} badges={plugin.isEnabled ? <HealthBadge tone="ok">On</HealthBadge> : <HealthBadge tone="neutral" showDot={false}>Off</HealthBadge>} />
            <p className="text-[13px] text-[var(--vora-text-secondary)]">{plugin.isEnabled ? 'Already working, no key needed.' : 'Turned off in Plugins. Turn it back on there to use it.'}</p>
        </SetupCard>
    );
}

export function LastFmStep({ plugins, onPluginsChanged, serverId, content }: SetupStepProps) {
    return (
        <>
            <StepHeading eyebrow="Music" title="Music info" lead="Vora asks ListenBrainz and MusicBrainz, two free and open music databases, about every artist in your music library." />
            <WhyNote>
                <b className="font-semibold text-[var(--vora-text-primary)]">What it gives you:</b> listener counts for artists ("1.2M listeners"), artist genres and biographies (from Wikipedia), similar artists, and better mixes and recommendations. None of that needs an account or key.{' '}
                <b className="font-semibold text-[var(--vora-text-primary)]">Song and album popularity</b> needs no key for songs and albums whose tags carry MusicBrainz ids (files tagged with MusicBrainz Picard do). A ListenBrainz token adds the artist's top songs and albums, which also covers files without those tags: paste yours below, or Vora uses the token of anyone on this server who links their ListenBrainz account.{' '}
                <b className="font-semibold text-[var(--vora-text-primary)]">Scrobbling</b> is optional: each user can link their own ListenBrainz account under Account → Connections so the songs they play are logged there.
            </WhyNote>
            <BuiltInSource plugin={findPlugin(plugins, 'listenbrainz_listening')} title="ListenBrainz" subtitle="Listener counts, similar artists and scrobbling" />
            <SetupPluginCard
                pluginId="listenbrainz_listening"
                title="ListenBrainz token"
                subtitle="Optional: popularity for songs and albums without MusicBrainz tags"
                fieldKeys={PLUGIN_FIELDS.listenBrainz}
                plugin={findPlugin(plugins, 'listenbrainz_listening')}
                serverId={serverId}
                onChanged={onPluginsChanged}
            />
            <BuiltInSource plugin={findPlugin(plugins, 'musicbrainz_metadata')} title="MusicBrainz" subtitle="Genres, tags and Wikipedia biographies" />
            {!content.moviesAndShows && (
                <SetupPluginCard pluginId="fanart_artwork" title="Fanart.tv" subtitle="Artist pictures, album covers and backgrounds" recommended="Best artwork" fieldKeys={PLUGIN_FIELDS.fanart} plugin={findPlugin(plugins, 'fanart_artwork')} serverId={serverId} onChanged={onPluginsChanged} />
            )}
            <SetupPluginCard
                pluginId="lastfm_listening"
                title="Last.fm"
                subtitle="Optional: Last.fm scrobbling, and Last.fm figures where ListenBrainz has none"
                note={<Hint>Last.fm now needs a paid Last.fm Pro subscription for an API key to read popularity, tags or similar artists. A free key can still scrobble. Leave this empty unless you have one.</Hint>}
                fieldKeys={PLUGIN_FIELDS.lastFm}
                plugin={findPlugin(plugins, 'lastfm_listening')}
                serverId={serverId}
                onChanged={onPluginsChanged}
            />
        </>
    );
}

export function LyricsStep({ plugins, onPluginsChanged, serverId }: SetupStepProps) {
    const lrclib = findPlugin(plugins, 'lrclib_lyrics');
    return (
        <>
            <StepHeading eyebrow="Music" title="Lyrics" lead="Show lyrics in the player, synced line by line when available." />
            {lrclib && (
                <SetupCard>
                    <CardHeading title="LRCLIB" subtitle="Synced lyrics for most popular songs" badges={lrclib.isEnabled ? <HealthBadge tone="ok">On</HealthBadge> : <HealthBadge tone="neutral" showDot={false}>Off</HealthBadge>} />
                    <p className="text-[13px] text-[var(--vora-text-secondary)]">{lrclib.isEnabled ? 'Already working, no key needed.' : 'Turned off in Plugins. Turn it back on there to use it.'}</p>
                </SetupCard>
            )}
            <SetupPluginCard pluginId="genius_lyrics" title="Genius" subtitle="Backup lyrics for songs LRCLIB doesn't have" recommended="Optional backup" fieldKeys={PLUGIN_FIELDS.genius} plugin={findPlugin(plugins, 'genius_lyrics')} serverId={serverId} onChanged={onPluginsChanged} />
        </>
    );
}

export function AiStep({ plugins, onPluginsChanged, serverId, content, settings, onSettings }: SetupStepProps) {
    const uses: [string, string][] = [
        ['Chronological order', 'Puts a collection like the Marvel films in story order without you sorting it by hand.'],
        ['AI lists', 'Builds a collection from a description, such as "90s heist movies", and keeps it up to date.'],
        ['Recommendations', 'Goes beyond the built-in suggestions with themed picks based on what each person watches.'],
        ...(content.music ? [['AI playlists', '"Make me a playlist for a rainy Sunday", plus fresh themed mixes every week.'] as [string, string]] : []),
    ];
    return (
        <>
            <StepHeading eyebrow="AI" title="AI features" lead="With OpenAI, or a model you run yourself, Vora can do jobs you would otherwise do by hand and goes further than its built-in suggestions and mixes." />
            <SetupCard>
                <span className="text-xs font-bold uppercase tracking-widest text-[var(--vora-text-muted)]">What it powers</span>
                <ul className="grid gap-2 sm:grid-cols-2">
                    {uses.map(([title, detail]) => (
                        <li key={title} className="rounded-md border border-[var(--vora-border-subtle)] bg-[var(--vora-bg-sunken)] px-3 py-2.5">
                            <b className="block font-semibold text-[var(--vora-text-primary)]">{title}</b>
                            <span className="text-[13px] text-[var(--vora-text-muted)]">{detail}</span>
                        </li>
                    ))}
                </ul>
            </SetupCard>
            <SetupAiCard plugin={findPlugin(plugins, 'openai_recommendations')} serverId={serverId} onChanged={onPluginsChanged}>
                {content.music && (
                    <div className="border-t border-dashed border-[var(--vora-border-strong)] pt-4">
                        <SwitchRow id="setup-ai-music" label="Turn on AI music playlists" description={'Off by default. Users get "Make me a playlist for…" on the Music page and weekly AI mixes. Needs an embedding model.'} checked={settings.enableAiMusicPlaylists} onChange={on => onSettings({ enableAiMusicPlaylists: on })} />
                    </div>
                )}
            </SetupAiCard>
        </>
    );
}

export function DoneStep({ settings, features, plugins, status, steps, content, serverId }: SetupStepProps) {
    const accountPath = serverId ? `/server/${serverId}/account` : '/account';
    const rows = steps
        .filter(s => s.group !== '' && s.id !== 'content')
        .map(s => ({ ...s, outcome: stepOutcome(s.id, { settings, features, plugins, status }) }));

    return (
        <>
            <StepHeading eyebrow="All set" title="The groundwork is set" lead="Your server is configured. The last step is adding your libraries: the folders where your files live. Vora scans them and uses everything you just set up." />
            <ul className="grid gap-2 sm:grid-cols-2 xl:grid-cols-3">
                {rows.map(({ id, title, outcome }) => (
                    <li key={id} className="flex min-w-0 items-center justify-between gap-2.5 rounded-md border border-[var(--vora-border-subtle)] bg-[var(--vora-bg-surface)] px-3 py-2.5">
                        <b className="truncate font-semibold text-[var(--vora-text-primary)]">{title}</b>
                        <span className="shrink-0"><HealthBadge tone={outcome.state === 'set' ? 'ok' : 'neutral'} showDot={outcome.state === 'set'}>{outcome.label}</HealthBadge></span>
                    </li>
                ))}
            </ul>
            {content.moviesAndShows && (
                <WhyNote>
                    <b className="font-semibold text-[var(--vora-text-primary)]">Coming from Plex?</b> Once your libraries are scanned, each person can bring over what they've watched and their ratings, at the bottom of their{' '}
                    <Link to={accountPath} className={textLinkClass}>account settings</Link>.
                </WhyNote>
            )}
            <Hint>
                Anything skipped can be set up later in Plugins or System Settings, or by running this guide again from System Settings.
                What new profiles and devices start with (audio and subtitle languages, auto-skip, autoplay, asking before Back closes an app) is under{' '}
                <Link to={resolveAdminPath('/admin/client-defaults', serverId)} className={textLinkClass}>Client Defaults</Link>.
                Have a backup to bring in? <Link to={resolveAdminPath('/admin/backups', serverId)} className={textLinkClass}>Restore it</Link>.
            </Hint>
        </>
    );
}
