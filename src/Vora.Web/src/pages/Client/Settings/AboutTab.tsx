import { StorageKeys } from '../../../utils/storageKeys';
import { useDesktopPlayback } from '../../../desktop/useDesktopPlayback';
import { chipClass } from '../../../components/Client/Primitives/controlClasses';

const COMMUNITY_LINKS = [
    { label: 'Discord', url: 'https://discord.gg/X8UsBptTGB' },
    { label: 'Reddit', url: 'https://www.reddit.com/r/VoraMediaServer' },
    { label: 'Report an issue', url: 'https://github.com/axufuris/VoraMediaServer/issues' },
    { label: 'getvora.net', url: 'https://getvora.net' },
];

export default function AboutTab() {
    const { bridge } = useDesktopPlayback();
    return (
        <div className="space-y-6">
            <section className="vora-card p-6">
                <h2 className="m-0 mb-1 text-base font-semibold" style={{ color: 'var(--vora-text-primary)' }}>About this client</h2>
                <p className="m-0 mb-4 text-sm" style={{ color: 'var(--vora-text-muted)' }}>Vora is a self-hosted media server. {bridge ? 'This is the client running in Vora Desktop.' : 'This is the client running in your browser.'}</p>
                <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
                    <div className="rounded-md p-3" style={{ background: 'var(--vora-bg-sunken)', border: '1px solid var(--vora-border-subtle)' }}>
                        <div className="text-xs font-semibold uppercase tracking-wider" style={{ color: 'var(--vora-text-muted)' }}>Client build</div>
                        <div className="mt-1 text-sm" style={{ color: 'var(--vora-text-primary)' }}>{import.meta.env.MODE ?? 'unknown'}</div>
                    </div>
                    <div className="rounded-md p-3" style={{ background: 'var(--vora-bg-sunken)', border: '1px solid var(--vora-border-subtle)' }}>
                        <div className="text-xs font-semibold uppercase tracking-wider" style={{ color: 'var(--vora-text-muted)' }}>Device id</div>
                        <div className="mt-1 truncate text-sm" style={{ color: 'var(--vora-text-primary)' }} title={localStorage.getItem(StorageKeys.deviceId) ?? ''}>{localStorage.getItem(StorageKeys.deviceId) ?? '—'}</div>
                    </div>
                    {bridge && (
                        <div className="rounded-md p-3" style={{ background: 'var(--vora-bg-sunken)', border: '1px solid var(--vora-border-subtle)' }}>
                            <div className="text-xs font-semibold uppercase tracking-wider" style={{ color: 'var(--vora-text-muted)' }}>App</div>
                            <div className="mt-1 text-sm" style={{ color: 'var(--vora-text-primary)' }}>Vora Desktop {bridge.shellVersion} ({bridge.channel})</div>
                        </div>
                    )}
                </div>
            </section>
            <section className="vora-card p-6">
                <h2 className="m-0 mb-1 text-base font-semibold" style={{ color: 'var(--vora-text-primary)' }}>Community &amp; help</h2>
                <p className="m-0 mb-4 text-sm" style={{ color: 'var(--vora-text-muted)' }}>Get help, report bugs, suggest features and see what's coming next.</p>
                <div className="flex flex-wrap gap-2">
                    {COMMUNITY_LINKS.map(link => (
                        <a key={link.url} href={link.url} target="_blank" rel="noopener noreferrer" className={chipClass('lg')}>
                            {link.label}
                        </a>
                    ))}
                </div>
            </section>
        </div>
    );
}
