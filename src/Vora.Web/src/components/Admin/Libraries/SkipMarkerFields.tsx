import { useEffect, useState, type ReactNode } from 'react';
import { Link } from 'react-router-dom';
import { pluginAdminService } from '../../../api/System/pluginAdminService';
import { resolveAdminPath } from '../Shell/adminNavData';
import { MARKER_SOURCES, looksOnline, type MarkerSource } from './markerSources';
import { SelectField } from '../../Client/Primitives/Field';

interface SkipMarkerFieldsProps {
    source: MarkerSource;
    serverId?: string;
    onSourceChange: (source: MarkerSource) => void;
    findOnPlaybackSwitch: ReactNode;
}

const MARKER_PROVIDER_TYPE = 'SkipMarkers';

export default function SkipMarkerFields({ source, serverId, onSourceChange, findOnPlaybackSwitch }: SkipMarkerFieldsProps) {
    const selected = MARKER_SOURCES.find(option => option.value === source) ?? MARKER_SOURCES[0];
    const online = looksOnline(selected.value);
    const [providerOn, setProviderOn] = useState<boolean | null>(null);

    useEffect(() => {
        if (!online) return;
        let cancelled = false;
        pluginAdminService.getPlugins(serverId)
            .then(plugins => {
                if (!cancelled) setProviderOn(plugins.some(plugin => plugin.type === MARKER_PROVIDER_TYPE && plugin.isEnabled));
            })
            .catch(() => {
                if (!cancelled) setProviderOn(null);
            });
        return () => { cancelled = true; };
    }, [online, serverId]);

    const pluginsLink = <Link to={resolveAdminPath('/admin/plugins', serverId)} className="font-semibold text-[var(--vora-accent-text)] hover:underline">Plugins</Link>;

    return (
        <div className="grid grid-cols-1 md:grid-cols-2 gap-6">
            <div>
                <label htmlFor="marker-source" className="block text-xs font-bold uppercase tracking-widest text-[var(--vora-text-muted)] mb-1.5">Marker source</label>
                <SelectField
                    id="marker-source"
                    value={selected.value}
                    onChange={e => onSourceChange(e.target.value as MarkerSource)}
                >
                    {MARKER_SOURCES.map(option => <option key={option.value} value={option.value}>{option.label}</option>)}
                </SelectField>
                <p className="text-xs text-[var(--vora-text-muted)] mt-1.5">
                    {selected.help}
                    {online && (
                        <>
                            {' '}The intro and credits switches above pick which kinds are kept. New titles are looked up as soon as they are scanned, and Scanning &amp; Analysis → Intros &amp; Credits sets when they are asked again. Set up providers and sharing on the{' '}
                            {pluginsLink} page.
                        </>
                    )}
                </p>
                {online && (
                    <p className="text-xs text-[var(--vora-text-muted)] mt-1.5">
                        TheIntroDB is sent the title’s TMDB, TVDB or IMDb id, the season and episode numbers and the file’s length, never file names. Without an API key it allows 30 requests every 10 seconds and 2,000 title lookups a day.
                    </p>
                )}
                {online && providerOn === false && (
                    <p role="alert" className="text-xs font-semibold text-[var(--vora-warning-text)] mt-1.5">
                        No marker provider is turned on, so this library gets no online markers. Turn one on on the {pluginsLink} page.
                    </p>
                )}
            </div>
            {online && <div className="md:mt-6">{findOnPlaybackSwitch}</div>}
        </div>
    );
}
