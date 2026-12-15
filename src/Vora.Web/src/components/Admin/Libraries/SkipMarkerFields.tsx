import type { ReactNode } from 'react';
import { Link } from 'react-router-dom';
import { resolveAdminPath } from '../Shell/adminNavData';
import { MARKER_SOURCES, looksOnline, type MarkerSource } from './markerSources';

interface SkipMarkerFieldsProps {
    source: MarkerSource;
    serverId?: string;
    onSourceChange: (source: MarkerSource) => void;
    findOnPlaybackSwitch: ReactNode;
}

export default function SkipMarkerFields({ source, serverId, onSourceChange, findOnPlaybackSwitch }: SkipMarkerFieldsProps) {
    const selected = MARKER_SOURCES.find(option => option.value === source) ?? MARKER_SOURCES[0];
    const online = looksOnline(selected.value);

    return (
        <div className="grid grid-cols-1 md:grid-cols-2 gap-6">
            <div>
                <label htmlFor="marker-source" className="block text-xs font-bold uppercase tracking-widest text-[var(--vora-text-muted)] mb-1.5">Marker source</label>
                <select
                    id="marker-source"
                    value={selected.value}
                    onChange={e => onSourceChange(e.target.value as MarkerSource)}
                    className="vora-input cursor-pointer"
                >
                    {MARKER_SOURCES.map(option => <option key={option.value} value={option.value}>{option.label}</option>)}
                </select>
                <p className="text-xs text-[var(--vora-text-muted)] mt-1.5">
                    {selected.help}
                    {online && (
                        <>
                            {' '}The intro and credits switches above pick which kinds are kept. New titles are looked up by the daily sync (System Settings → Core → Online Markers). Set up providers and sharing on the{' '}
                            <Link to={resolveAdminPath('/admin/plugins', serverId)} className="font-semibold text-[var(--vora-accent-text)] hover:underline">Plugins</Link> page.
                        </>
                    )}
                </p>
            </div>
            {online && <div className="md:mt-6">{findOnPlaybackSwitch}</div>}
        </div>
    );
}
