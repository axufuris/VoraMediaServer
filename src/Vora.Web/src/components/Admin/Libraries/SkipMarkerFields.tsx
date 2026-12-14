import { Link } from 'react-router-dom';
import { resolveAdminPath } from '../Shell/adminNavData';
import { MARKER_SOURCES, looksOnline, type MarkerSource } from './markerSources';

interface SkipMarkerFieldsProps {
    source: MarkerSource;
    findOnPlayback: boolean;
    serverId?: string;
    onSourceChange: (source: MarkerSource) => void;
    onFindOnPlaybackChange: (find: boolean) => void;
}

export default function SkipMarkerFields({ source, findOnPlayback, serverId, onSourceChange, onFindOnPlaybackChange }: SkipMarkerFieldsProps) {
    const selected = MARKER_SOURCES.find(option => option.value === source) ?? MARKER_SOURCES[1];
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
                            {' '}Set up providers, sharing and the daily sync on the{' '}
                            <Link to={resolveAdminPath('/admin/plugins', serverId)} className="font-semibold text-[var(--vora-accent-text)] hover:underline">Plugins</Link> page.
                        </>
                    )}
                </p>
            </div>
            {selected.value !== 'Off' && (
                <div>
                    <label className="flex items-center gap-3 cursor-pointer select-none md:mt-6">
                        <input
                            type="checkbox"
                            checked={findOnPlayback}
                            onChange={e => onFindOnPlaybackChange(e.target.checked)}
                            className="w-4 h-4 accent-[var(--vora-accent-500)] cursor-pointer"
                        />
                        <span className="text-sm text-[var(--vora-text-primary)]">Find markers on playback</span>
                    </label>
                    <p className="text-xs text-[var(--vora-text-muted)] mt-1.5">
                        {online && selected.value === 'OnlinePreferred'
                            ? 'When a title with no markers starts playing, ask online first, then detect what is still missing on this server.'
                            : online
                                ? 'When a title with no markers starts playing, ask the marker providers for it right away.'
                                : 'When a title with no markers starts playing, detect its markers right away instead of waiting for the schedule.'}
                    </p>
                </div>
            )}
        </div>
    );
}
