import { useEffect, useState, type FormEvent } from 'react';
import { readerAppService, type CreatedReaderAppKey, type ReaderAppKey, type ReaderApps } from '../../../api/ReaderApps/readerAppService';
import Button from '../../../components/Client/Primitives/Button';
import { TextField } from '../../../components/Client/Primitives/Field';
import { useDialog } from '../../../dialogs';
import { copyText } from '../../../utils/copyText';

const LONGEST_NAME = 64;
const PANEL = { background: 'var(--vora-bg-sunken)', border: '1px solid var(--vora-border-subtle)' };

interface ReadingAppsTabProps {
    serverId?: string;
    serverUrl: string;
    profileName: string;
}

export default function ReadingAppsTab({ serverId, serverUrl, profileName }: ReadingAppsTabProps) {
    const dialog = useDialog();
    const [apps, setApps] = useState<ReaderApps | null>(null);
    const [failed, setFailed] = useState(false);
    const [name, setName] = useState('');
    const [isMaking, setIsMaking] = useState(false);
    const [made, setMade] = useState<CreatedReaderAppKey | null>(null);

    useEffect(() => {
        let cancelled = false;
        readerAppService.get(serverId)
            .then(found => { if (!cancelled) setApps(found); })
            .catch(() => { if (!cancelled) setFailed(true); });
        return () => { cancelled = true; };
    }, [serverId]);

    if (failed) return <p role="alert" className="text-sm" style={{ color: 'var(--vora-danger-text)' }}>Reading apps couldn't be loaded. Try again in a moment.</p>;
    if (!apps) return <p className="text-sm" style={{ color: 'var(--vora-text-muted)' }}>Loading…</p>;

    const address = (path: string) => serverUrl.replace(/\/+$/, '') + path;

    const makeKey = async (event: FormEvent) => {
        event.preventDefault();
        if (!name.trim() || isMaking) return;
        setIsMaking(true);
        try {
            const created = await readerAppService.createKey(name.trim(), serverId);
            setMade(created);
            setApps({ ...apps, keys: [...apps.keys, created.key] });
            setName('');
        } catch {
            void dialog.alert("The key couldn't be made. Try again in a moment.");
        } finally {
            setIsMaking(false);
        }
    };

    const removeKey = async (key: ReaderAppKey) => {
        const confirmed = await dialog.confirm({
            title: 'Remove this key?',
            message: `${key.name} (${key.prefix}…) can't reach your books any more. Files it already downloaded stay on the device.`,
            confirmText: 'Remove key',
            cancelText: 'Cancel',
            tone: 'danger',
        });
        if (!confirmed) return;
        try {
            await readerAppService.removeKey(key.id, serverId);
            setApps(current => current && { ...current, keys: current.keys.filter(other => other.id !== key.id) });
            setMade(current => current?.key.id === key.id ? null : current);
        } catch {
            void dialog.alert("The key couldn't be removed. Try again in a moment.");
        }
    };

    return (
        <div className="space-y-6">
            <section className="vora-card p-6">
                <h2 className="m-0 mb-1 text-base font-semibold" style={{ color: 'var(--vora-text-primary)' }}>Connect a reading app</h2>
                <p className="m-0 mb-5 text-sm" style={{ color: 'var(--vora-text-muted)' }}>
                    Apps such as KOReader can browse your books and comics and keep your place in step with Vora. Give each app its own key, and enter the key as the password.
                </p>
                <div className="space-y-4">
                    <CopyRow id="reading-app-catalog" label="Catalog address (OPDS)" value={address(apps.catalogPath)} />
                    <CopyRow id="reading-app-sync" label="KOReader progress sync server" value={address(apps.syncPath)} />
                    <CopyRow id="reading-app-user" label="User name" value={profileName} />
                </div>
                {!apps.canDownload && (
                    <p className="m-0 mt-5 rounded p-4 text-sm" style={{ ...PANEL, color: 'var(--vora-text-secondary)' }}>
                        Your account can't download book files, so the catalog lists only comics, which are read page by page. An admin can allow downloads for your account.
                    </p>
                )}
            </section>

            <section className="vora-card p-6">
                <h2 className="m-0 mb-1 text-base font-semibold" style={{ color: 'var(--vora-text-primary)' }}>Keys</h2>
                <p className="m-0 mb-5 text-sm" style={{ color: 'var(--vora-text-muted)' }}>A key opens this profile's books and comics in reading apps and nothing else. Remove it when you stop using the app or lose the device.</p>

                <form onSubmit={event => void makeKey(event)} className="mb-5 flex items-end gap-3 max-md:flex-wrap">
                    <div className="min-w-0 flex-1 max-md:basis-full">
                        <label htmlFor="reading-app-name" className="mb-1 block text-sm font-medium" style={{ color: 'var(--vora-text-secondary)' }}>App or device</label>
                        <TextField id="reading-app-name" value={name} maxLength={LONGEST_NAME} placeholder="KOReader on my Kobo" autoComplete="off" className="w-full" onChange={event => setName(event.target.value)} />
                    </div>
                    <Button type="submit" variant="primary" disabled={!name.trim() || isMaking}>Make a key</Button>
                </form>

                {made && (
                    <div className="mb-5 rounded-md p-4" style={PANEL}>
                        <p role="status" className="m-0 mb-3 text-sm font-semibold" style={{ color: 'var(--vora-warning-text)' }}>
                            This is the only time the key for {made.key.name} is shown. Enter it in the app now.
                        </p>
                        <CopyRow id="reading-app-secret" label="Password" value={made.secret} />
                    </div>
                )}

                {apps.keys.length === 0 ? (
                    <p className="m-0 rounded p-4 text-sm" style={{ ...PANEL, color: 'var(--vora-text-muted)' }}>No keys yet.</p>
                ) : (
                    <ul aria-label="Keys" className="m-0 list-none space-y-2 p-0">
                        {apps.keys.map(key => (
                            <li key={key.id} className="flex items-center justify-between gap-3 rounded-md p-3" style={PANEL}>
                                <div className="min-w-0">
                                    <p className="m-0 truncate text-sm font-medium" style={{ color: 'var(--vora-text-primary)' }}>{key.name}</p>
                                    <p className="m-0 mt-0.5 text-xs" style={{ color: 'var(--vora-text-muted)' }}><code>{key.prefix}…</code> · {lastUsed(key)}</p>
                                </div>
                                <Button type="button" variant="danger-soft" size="xs" aria-label={`Remove ${key.name}`} onClick={() => void removeKey(key)}>Remove</Button>
                            </li>
                        ))}
                    </ul>
                )}
            </section>
        </div>
    );
}

function lastUsed(key: ReaderAppKey): string {
    if (!key.lastUsedAt) return 'Not used yet';
    const when = new Date(key.lastUsedAt).toLocaleString(undefined, { dateStyle: 'medium', timeStyle: 'short' });
    return key.lastUsedFrom ? `Last used ${when} from ${key.lastUsedFrom}` : `Last used ${when}`;
}

function CopyRow({ id, label, value }: { id: string; label: string; value: string }) {
    const [copied, setCopied] = useState(false);

    return (
        <div>
            <label htmlFor={id} className="mb-1 block text-sm font-medium" style={{ color: 'var(--vora-text-secondary)' }}>{label}</label>
            <div className="flex items-center gap-2">
                <TextField id={id} readOnly value={value} autoComplete="off" spellCheck={false} onFocus={event => event.currentTarget.select()} className="min-w-0 flex-1 font-mono" />
                <Button type="button" size="xs" className="shrink-0" aria-label={copied ? `${label} copied` : `Copy ${label}`} onClick={() => void copyText(value).then(setCopied)}>{copied ? 'Copied' : 'Copy'}</Button>
            </div>
        </div>
    );
}
