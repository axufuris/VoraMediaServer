import { useEffect, useState, useCallback } from 'react';
import { systemSettingsAdminService, type ServerSettings } from '../../../api/System/systemSettingsAdminService';
import { remoteAccessService, type RemoteAccessStatus } from '../../../api/System/remoteAccessService';
import HealthBadge from '../Primitives/HealthBadge';
import { errorDetail } from '../../../utils/apiError';
import { homeAddressBeside, isTailscaleAddress, summarizeRemoteAccess } from './remoteAccessSummary';
import FieldLabel from '../Primitives/FieldLabel';
import Button from '../../Client/Primitives/Button';
import { SelectField, TextField } from '../../Client/Primitives/Field';
import Checkbox from '../Primitives/Checkbox';
import { REMOTE_BITRATES } from '../../../utils/serverSettingOptions';
import { CARD_COLUMNS } from '../Primitives/wideLayout';

interface RemoteAccessTabProps {
    serverId?: string;
    showModal: (title: string, message: string, isError?: boolean) => void;
}

function FieldHint({ children }: { children: React.ReactNode }) {
    return <p className="text-xs text-[var(--vora-text-muted)] mt-2">{children}</p>;
}

export default function RemoteAccessTab({ serverId, showModal }: RemoteAccessTabProps) {
    const [serverSettings, setServerSettings] = useState<ServerSettings | null>(null);
    const [remoteStatus, setRemoteStatus] = useState<RemoteAccessStatus | null>(null);
    const [applied, setApplied] = useState<RemoteAccessStatus | null>(null);
    const [isSaving, setIsSaving] = useState(false);
    const [isCheckingRemote, setIsCheckingRemote] = useState(false);

    const loadData = useCallback(async () => {
        setIsCheckingRemote(true);
        try {
            const [settings, status] = await Promise.all([
                systemSettingsAdminService.getServerSettings(serverId),
                remoteAccessService.getRemoteAccessStatus(serverId),
            ]);
            setServerSettings(settings);
            setRemoteStatus(status);
            setApplied(status);
        } catch (err) {
            showModal('Error', errorDetail(err, 'Failed to load remote access settings'), true);
        } finally {
            setIsCheckingRemote(false);
        }
    }, [serverId, showModal]);

    useEffect(() => {
        loadData();
    }, [loadData]);

    const handleSaveRemote = async (e: React.SyntheticEvent) => {
        e.preventDefault();
        if (!serverSettings || !remoteStatus) return;
        setIsSaving(true);
        setIsCheckingRemote(true);
        try {
            await systemSettingsAdminService.updateServerSettings(serverSettings, serverId);
            const updatedStatus = await remoteAccessService.updateRemoteAccess({
                isEnabled: remoteStatus.isEnabled,
                manuallySpecifyPort: remoteStatus.manuallySpecifyPort,
                publicPort: remoteStatus.publicPort,
                externalUrl: remoteStatus.externalUrl,
            }, serverId);
            setRemoteStatus(updatedStatus);
            setApplied(updatedStatus);
            showModal('Success', 'Remote access settings applied successfully.');
        } catch (err) {
            showModal('Error', errorDetail(err, 'Failed to apply remote access settings'), true);
        } finally {
            setIsSaving(false);
            setIsCheckingRemote(false);
        }
    };

    const handleToggleRemoteStatus = async () => {
        if (!serverSettings || !remoteStatus) return;
        setIsSaving(true);
        setIsCheckingRemote(true);
        try {
            const newEnabledState = !remoteStatus.isEnabled;
            const updatedStatus = await remoteAccessService.updateRemoteAccess({
                isEnabled: newEnabledState,
                manuallySpecifyPort: remoteStatus.manuallySpecifyPort,
                publicPort: remoteStatus.publicPort,
                externalUrl: remoteStatus.externalUrl,
            }, serverId);
            setRemoteStatus(updatedStatus);
            setApplied(updatedStatus);
        } catch (err) {
            showModal('Error', errorDetail(err, 'Failed to toggle remote access'), true);
        } finally {
            setIsSaving(false);
            setIsCheckingRemote(false);
        }
    };

    if (!serverSettings || !remoteStatus || !applied) return (
        <div role="status">
            <p className="mb-4 text-sm text-[var(--vora-text-secondary)]">Checking how this server is reached. This can take a few seconds.</p>
            <div className="vora-skeleton h-32" />
        </div>
    );

    const summary = summarizeRemoteAccess(applied, homeAddressBeside(applied.externalUrl, window.location.origin));
    const statusTone = summary.tone;
    const appliedUrl = applied.isEnabled ? applied.externalUrl : null;
    const editingUrl = (remoteStatus.externalUrl ?? '').trim().length > 0;
    const routeArrowColor = statusTone === 'ok' ? 'text-[var(--vora-success-500)]' : statusTone === 'info' || statusTone === 'neutral' ? 'text-[var(--vora-text-muted)]' : 'text-[var(--vora-danger-500)]';

    return (
        <form onSubmit={handleSaveRemote} className="space-y-6 pt-2">
            <div className={CARD_COLUMNS}>
                <section className="vora-card p-6 relative">
                    {isCheckingRemote && (
                        <div className="absolute inset-0 bg-[var(--vora-bg-surface)]/85 backdrop-blur-sm flex flex-col items-center justify-center z-10 rounded-[var(--vora-shape-panel)]">
                            <div className="animate-spin rounded-full h-8 w-8 border-t-2 border-b-2 border-[var(--vora-accent-500)] mb-2"></div>
                            <span className="text-[var(--vora-text-secondary)] font-medium text-sm">Checking network status…</span>
                        </div>
                    )}

                    <div className="flex items-start gap-4 mb-6 pb-6 border-b border-[var(--vora-border-subtle)]">
                        <div className={`p-3 rounded-full shrink-0 ${
                            statusTone === 'ok' ? 'bg-[var(--vora-success-soft)] text-[var(--vora-success-text)]' :
                            statusTone === 'error' ? 'bg-[var(--vora-danger-soft)] text-[var(--vora-danger-text)]' :
                            statusTone === 'info' ? 'bg-[var(--vora-info-soft)] text-[var(--vora-info-text)]' :
                            'bg-[var(--vora-bg-sunken)] text-[var(--vora-text-muted)]'
                        }`}>
                            <svg className="w-7 h-7" fill="none" stroke="currentColor" viewBox="0 0 24 24"><path strokeLinecap="round" strokeLinejoin="round" strokeWidth={1.75} d="M21 12a9 9 0 01-9 9m9-9a9 9 0 00-9-9m9 9H3m9 9a9 9 0 01-9-9m9 9c1.657 0 3-4.03 3-9s-1.343-9-3-9m0 18c-1.657 0-3-4.03-3-9s1.343-9 3-9m-9 9a9 9 0 019-9" /></svg>
                        </div>
                        <div className="flex-1 min-w-0">
                            <h3 className="text-base font-semibold text-[var(--vora-text-primary)] flex items-center gap-2">
                                {summary.title}
                                <HealthBadge tone={statusTone}>{applied.isEnabled ? 'On' : 'Off'}</HealthBadge>
                            </h3>
                            {summary.detail && (
                                <p className={`text-sm mt-1 max-w-xl ${statusTone === 'error' ? 'text-[var(--vora-danger-text)]' : statusTone === 'warn' ? 'text-[var(--vora-warning-text)]' : 'text-[var(--vora-text-muted)]'}`}>{summary.detail}</p>
                            )}
                            {summary.reason && (
                                <p className="text-xs mt-2 max-w-xl text-[var(--vora-text-muted)]">What the server saw: {summary.reason}</p>
                            )}
                        </div>
                    </div>

                    {appliedUrl ? (
                        <div className="flex flex-wrap items-center gap-x-3 gap-y-2 text-sm">
                            <span className="text-xs uppercase tracking-widest font-semibold text-[var(--vora-text-muted)]">This server</span>
                            <span className="font-mono text-[var(--vora-text-primary)]">port {applied.localPort}</span>
                            <svg className="w-4 h-4 text-[var(--vora-success-500)]" fill="none" stroke="currentColor" viewBox="0 0 24 24"><path strokeLinecap="round" strokeLinejoin="round" strokeWidth={2} d="M14 5l7 7m0 0l-7 7m7-7H3" /></svg>
                            <span className="text-xs uppercase tracking-widest font-semibold text-[var(--vora-text-muted)]">{isTailscaleAddress(appliedUrl) ? 'Tailscale' : 'Your proxy or tunnel'}</span>
                            <svg className={`w-4 h-4 ${routeArrowColor}`} fill="none" stroke="currentColor" viewBox="0 0 24 24"><path strokeLinecap="round" strokeLinejoin="round" strokeWidth={2} d="M14 5l7 7m0 0l-7 7m7-7H3" /></svg>
                            <span className="font-mono text-[var(--vora-text-primary)] break-all">{appliedUrl}</span>
                        </div>
                    ) : (
                        <div className="flex flex-wrap items-center gap-x-3 gap-y-2 text-sm">
                            <span className="text-xs uppercase tracking-widest font-semibold text-[var(--vora-text-muted)]">Private</span>
                            <span className="font-mono text-[var(--vora-text-primary)]">{applied.localIp}:{applied.localPort}</span>
                            <svg className="w-4 h-4 text-[var(--vora-success-500)]" fill="none" stroke="currentColor" viewBox="0 0 24 24"><path strokeLinecap="round" strokeLinejoin="round" strokeWidth={2} d="M14 5l7 7m0 0l-7 7m7-7H3" /></svg>
                            <span className="text-xs uppercase tracking-widest font-semibold text-[var(--vora-text-muted)]">Public</span>
                            <span className="font-mono text-[var(--vora-text-primary)]">{applied.publicIp}:{applied.publicPort}</span>
                            <svg className={`w-4 h-4 ${routeArrowColor}`} fill="none" stroke="currentColor" viewBox="0 0 24 24"><path strokeLinecap="round" strokeLinejoin="round" strokeWidth={2} d="M14 5l7 7m0 0l-7 7m7-7H3" /></svg>
                            <span className="text-xs uppercase tracking-widest font-semibold text-[var(--vora-text-muted)]">Internet</span>
                        </div>
                    )}

                    {editingUrl ? (
                        <FieldHint>
                            Router port forwarding isn't used while a public address is set below: your proxy or tunnel carries the traffic, and Vora leaves your router alone.
                        </FieldHint>
                    ) : (
                    <>
                    <div className="mt-6 flex items-center gap-4 pt-6 border-t border-[var(--vora-border-subtle)]">
                        <label className="flex items-center gap-3 cursor-pointer group select-none">
                            <Checkbox
                                checked={remoteStatus.manuallySpecifyPort}
                                onChange={e => setRemoteStatus({ ...remoteStatus, manuallySpecifyPort: e.target.checked })}
                            />
                            <span className="text-sm font-medium text-[var(--vora-text-primary)]">Manually specify public port</span>
                        </label>
                        <TextField
                            type="number"
                            value={remoteStatus.publicPort}
                            onChange={e => setRemoteStatus({ ...remoteStatus, publicPort: parseInt(e.target.value) || 32080 })}
                            disabled={!remoteStatus.manuallySpecifyPort}
                            className="w-24 text-center"
                        />
                    </div>
                    <FieldHint>
                        Vora asks your router to open the port by itself (UPnP). If your router can't do that, tick the box above and forward the port in your router to the private IP and port shown.
                    </FieldHint>
                    </>
                    )}

                    <div className="mt-6 pt-6 border-t border-[var(--vora-border-subtle)]">
                        <FieldLabel>Public address (optional)</FieldLabel>
                        <TextField
                            type="text"
                            value={remoteStatus.externalUrl ?? ''}
                            onChange={e => setRemoteStatus({ ...remoteStatus, externalUrl: e.target.value })}
                            placeholder="https://vora.example.com"
                            className="max-w-md"
                        />
                        <FieldHint>
                            If you have a domain name, a reverse proxy or a tunnel, enter the address people open. Vora checks that it works, and you do not need to forward a port. Links in emails and sign-in with other services use this address too.
                        </FieldHint>
                        <FieldHint>
                            Tailscale: enter your Funnel address (https://your-server.your-tailnet.ts.net) for people outside your tailnet, or the Serve address if everyone uses the Tailscale app. Vora often can't test a Tailscale address from inside its container, so check it on a phone instead.
                        </FieldHint>
                    </div>
                </section>

                <section className="vora-card p-6">
                    <h3 className="text-base font-semibold text-[var(--vora-text-primary)] mb-4">Limits on speed</h3>
                    <div className="space-y-5">
                        <div>
                            <FieldLabel info="The upload speed of your home internet, which a speed test shows. Vora uses it to keep streams outside your home from asking for more than your line can send. A fixed limit below is used instead when you set one.">Internet Upload Speed (Mbps)</FieldLabel>
                            <TextField
                                type="number"
                                min={0}
                                value={serverSettings.internetUploadSpeedMbps || 0}
                                onChange={e => setServerSettings({ ...serverSettings, internetUploadSpeedMbps: parseInt(e.target.value) || 0 })}
                                className="w-32"
                            />
                            <FieldHint>Total upload bandwidth available to the server. 0 disables.</FieldHint>
                        </div>
                        <div>
                            <FieldLabel info="The most each stream may use when someone watches from outside your home. A lower limit helps a slow line, but Vora then converts larger files to fit, which takes processing power.">Limit Remote Stream Bitrate</FieldLabel>
                            <SelectField
                                value={serverSettings.maxRemoteStreamBitrateMbps || 0}
                                onChange={e => setServerSettings({ ...serverSettings, maxRemoteStreamBitrateMbps: parseInt(e.target.value) || 0 })}
                                className="max-w-md"
                            >
                                {REMOTE_BITRATES.map(([mbps, label]) => <option key={mbps} value={mbps}>{label}</option>)}
                            </SelectField>
                            <FieldHint>Caps the maximum bitrate for streams leaving your home network.</FieldHint>
                        </div>
                    </div>
                </section>
            </div>

            <div className="flex items-center gap-3">
                <Button type="submit" disabled={isSaving || isCheckingRemote} variant="primary">
                    {isSaving ? 'Applying…' : 'Apply settings'}
                </Button>
                <Button
                    type="button"
                    onClick={handleToggleRemoteStatus}
                    disabled={isSaving || isCheckingRemote}
                    variant={remoteStatus.isEnabled?'danger-soft':'primary'}
                >
                    {remoteStatus.isEnabled ? 'Disable remote access' : 'Enable remote access'}
                </Button>
            </div>
        </form>
    );
}
