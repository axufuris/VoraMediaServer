import { useState } from 'react';
import { musicService } from '../../api/Music/musicService';
import { useDialog } from '../../dialogs';
import ListenBrainzMark from '../Media/ListenBrainzMark';

export const LISTENBRAINZ_SETTINGS_URL = 'https://listenbrainz.org/settings/';

interface ListenBrainzConnectionPanelProps {
    serverId?: string;
    linkedAs?: string | null;
    onChanged: () => void;
}

export default function ListenBrainzConnectionPanel({ serverId, linkedAs, onChanged }: ListenBrainzConnectionPanelProps) {
    const dialog = useDialog();
    const [token, setToken] = useState('');
    const [busy, setBusy] = useState(false);
    const [errorMsg, setErrorMsg] = useState<string | null>(null);

    const link = async () => {
        if (!token.trim()) {
            setErrorMsg('Paste your ListenBrainz user token first.');
            return;
        }
        setBusy(true);
        setErrorMsg(null);
        try {
            await musicService.linkListenBrainz(token.trim(), serverId);
            setToken('');
            onChanged();
        } catch (err: unknown) {
            const reason = (err as { response?: { data?: { error?: string } } })?.response?.data?.error;
            setErrorMsg(reason || 'Could not link ListenBrainz. Try again in a minute.');
        } finally {
            setBusy(false);
        }
    };

    const unlink = async () => {
        const ok = await dialog.confirm('Unlink ListenBrainz from this profile? Plays from this profile will stop being sent to ListenBrainz.');
        if (!ok) return;
        setBusy(true);
        setErrorMsg(null);
        try {
            await musicService.unlinkListenBrainz(serverId);
            onChanged();
        } catch {
            setErrorMsg('Unlinking failed.');
        } finally {
            setBusy(false);
        }
    };

    return (
        <div className="bg-[color-mix(in_srgb,var(--vora-bg-canvas)_60%,transparent)] border border-[var(--vora-border-subtle)] rounded-lg p-5">
            <div className="flex items-start gap-4">
                <div className="w-12 h-12 rounded bg-[color-mix(in_srgb,var(--vora-listenbrainz-orange)_15%,transparent)] border border-[color-mix(in_srgb,var(--vora-listenbrainz-orange)_30%,transparent)] flex items-center justify-center shrink-0">
                    <ListenBrainzMark className="w-7 h-7" />
                </div>
                <div className="flex-1 min-w-0">
                    <div className="flex items-start justify-between gap-3">
                        <div>
                            <h3 className="text-lg font-bold text-[var(--vora-text-primary)]">ListenBrainz</h3>
                            <p className="text-sm text-[var(--vora-text-muted)] mt-0.5">
                                {linkedAs
                                    ? <>Linked as <span className="text-[var(--vora-accent-text)] font-bold">{linkedAs}</span>. Plays from this profile are sent to ListenBrainz.</>
                                    : 'Send the songs this profile plays to your ListenBrainz account, and show what you are listening to there. ListenBrainz is free and open.'}
                            </p>
                        </div>
                        {linkedAs && (
                            <button
                                type="button"
                                onClick={unlink}
                                disabled={busy}
                                className="text-sm px-3 py-1.5 bg-[var(--vora-bg-surface)] hover:bg-[var(--vora-bg-raised)] text-[var(--vora-text-secondary)] hover:text-[var(--vora-danger-text)] rounded font-bold transition-colors cursor-pointer disabled:opacity-50 shrink-0"
                            >
                                Unlink
                            </button>
                        )}
                    </div>

                    {!linkedAs && (
                        <div className="mt-4 border-t border-[var(--vora-border-subtle)] pt-4">
                            <label htmlFor="listenbrainz-token" className="block text-sm font-medium text-[var(--vora-text-muted)] mb-2">User token</label>
                            <div className="flex flex-col gap-2 sm:flex-row">
                                <input
                                    id="listenbrainz-token"
                                    type="password"
                                    autoComplete="off"
                                    value={token}
                                    onChange={e => setToken(e.target.value)}
                                    onKeyDown={e => {
                                        if (e.key === 'Enter') {
                                            e.preventDefault();
                                            void link();
                                        }
                                    }}
                                    placeholder="Paste the token from your ListenBrainz settings"
                                    className="flex-1 min-w-0 bg-[var(--vora-bg-sunken)] border border-[var(--vora-border-subtle)] rounded-md p-2.5 text-[var(--vora-text-primary)] outline-none focus:border-[var(--vora-accent-500)]"
                                />
                                <button
                                    type="button"
                                    onClick={link}
                                    disabled={busy}
                                    className="text-sm px-4 py-2 bg-[var(--vora-accent-500)] hover:bg-[var(--vora-accent-active)] text-[var(--vora-accent-contrast)] rounded font-bold transition-colors cursor-pointer disabled:opacity-50 shrink-0"
                                >
                                    {busy ? 'Checking...' : 'Link'}
                                </button>
                            </div>
                            <p className="mt-2 text-xs text-[var(--vora-text-disabled)]">
                                Your token is on your{' '}
                                <a href={LISTENBRAINZ_SETTINGS_URL} target="_blank" rel="noopener noreferrer" className="font-semibold text-[var(--vora-accent-text)] hover:underline">
                                    ListenBrainz settings page
                                </a>
                                . Vora checks it with ListenBrainz and never shows it again.
                            </p>
                        </div>
                    )}

                    {errorMsg && (
                        <div className="mt-3 text-sm text-[var(--vora-danger-text)] bg-[var(--vora-danger-soft)] border border-[var(--vora-danger-500)] rounded p-2.5">{errorMsg}</div>
                    )}
                </div>
            </div>
        </div>
    );
}
