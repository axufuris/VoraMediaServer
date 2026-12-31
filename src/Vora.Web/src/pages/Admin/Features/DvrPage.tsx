import { useEffect, useState, useCallback } from 'react';
import { useParams } from 'react-router-dom';
import { systemSettingsAdminService, type ServerSettings } from '../../../api/System/systemSettingsAdminService';
import FeatureToggle from '../../../components/Admin/Features/FeatureToggle';
import PageHeader from '../../../components/Admin/Primitives/PageHeader';
import { resolveAdminPath } from '../../../components/Admin/Shell/adminNavData';
import { useDialog } from '../../../dialogs';
import FolderPathInput from '../../../components/Admin/FolderBrowser/FolderPathInput';
import FieldLabel from '../../../components/Admin/Primitives/FieldLabel';
import WithInfo from '../../../components/Admin/Primitives/WithInfo';
import Button from '../../../components/Client/Primitives/Button';
import { SelectField, TextField } from '../../../components/Client/Primitives/Field';
import Checkbox from '../../../components/Admin/Primitives/Checkbox';
import { CARD_COLUMNS } from '../../../components/Admin/Primitives/wideLayout';

function SettingsCard({ title, description, children }: { title: string, description?: string, children: React.ReactNode }) {
    return (
        <section className="vora-card p-6">
            <h2 className="text-base font-semibold text-[var(--vora-text-primary)]">{title}</h2>
            {description && <p className="text-xs text-[var(--vora-text-muted)] mt-0.5 mb-4">{description}</p>}
            {!description && <div className="mb-4" />}
            {children}
        </section>
    );
}

function FieldHint({ children }: { children: React.ReactNode }) {
    return <p className="text-xs text-[var(--vora-text-muted)] mt-1.5">{children}</p>;
}

export default function DvrPage() {
    const { serverId } = useParams<{ serverId?: string }>();
    const dialog = useDialog();
    const [serverSettings, setServerSettings] = useState<ServerSettings | null>(null);
    const [isSaving, setIsSaving] = useState(false);

    const load = useCallback(async () => {
        try {
            const data = await systemSettingsAdminService.getServerSettings(serverId);
            setServerSettings(data);
        } catch {
            dialog.alert('Failed to load DVR settings.');
        }
    }, [serverId, dialog]);

    useEffect(() => { load(); }, [load]);

    const handleSave = async (e: React.SyntheticEvent) => {
        e.preventDefault();
        if (!serverSettings) return;
        setIsSaving(true);
        try {
            await systemSettingsAdminService.updateServerSettings(serverSettings, serverId);
            await dialog.alert('DVR settings saved.');
        } catch {
            await dialog.alert('Failed to save DVR settings.');
        } finally {
            setIsSaving(false);
        }
    };

    const set = <K extends keyof ServerSettings>(key: K, value: ServerSettings[K]) => {
        if (!serverSettings) return;
        setServerSettings({ ...serverSettings, [key]: value });
    };

    return (
        <div data-vora-page="">
            <PageHeader
                title="DVR"
                description="Where recordings go, how long they are kept, and what happens when two overlap."
            />

            <div className="px-8 max-md:px-4 pt-6 pb-10">
                <FeatureToggle
                    featureKey="dvr"
                    label="Enable DVR"
                    description="Lets people record shows from Live TV. When it is off, nobody sees the DVR tab or can set up a recording. Recordings you already have are kept. It also needs Live TV on."
                    serverId={serverId}
                />

                {!serverSettings ? (
                    <div className="vora-skeleton h-48" />
                ) : (
                    <form onSubmit={handleSave} className="space-y-6">
                        <div className={CARD_COLUMNS}>
                            <SettingsCard title="Storage">
                                <div className="space-y-5">
                                    <div>
                                        <FieldLabel>Folder for recordings</FieldLabel>
                                        <div className="max-w-xl">
                                            <FolderPathInput
                                                value={serverSettings.dvrStoragePath || ''}
                                                onChange={v => set('dvrStoragePath', v)}
                                                placeholder="/app/data/iptv/dvr"
                                                serverId={serverId}
                                                modalTitle="Select the folder for recordings"
                                            />
                                        </div>
                                        <FieldHint>
                                            Leave it blank to use the usual folder (<code className="font-mono text-[var(--vora-text-secondary)]">/app/data/iptv/dvr</code>).
                                        </FieldHint>
                                    </div>

                                    <div className="grid grid-cols-2 gap-4 max-w-xl">
                                        <div>
                                            <FieldLabel>Space for all recordings (GB)</FieldLabel>
                                            <TextField
                                                type="number"
                                                min={0}
                                                value={serverSettings.dvrMaxStorageGb}
                                                onChange={e => set('dvrMaxStorageGb', parseInt(e.target.value, 10) || 0)}
                                            />
                                            <FieldHint>0 = no limit. An account can have its own limit too.</FieldHint>
                                        </div>
                                        <div>
                                            <FieldLabel>Warn when this full (%)</FieldLabel>
                                            <TextField
                                                type="number"
                                                min={0}
                                                max={100}
                                                value={serverSettings.dvrStorageWarningPercent}
                                                onChange={e => set('dvrStorageWarningPercent', parseInt(e.target.value, 10) || 90)}
                                            />
                                            <FieldHint>Only when there is a limit.</FieldHint>
                                        </div>
                                    </div>

                                    <div className="max-w-xl">
                                        <FieldLabel>Delete watched recordings after (days)</FieldLabel>
                                        <TextField
                                            type="number"
                                            min={0}
                                            value={serverSettings.dvrAutoDeleteWatchedDays}
                                            onChange={e => set('dvrAutoDeleteWatchedDays', parseInt(e.target.value, 10) || 0)}
                                            className="w-32"
                                        />
                                        <FieldHint>0 = never. Checked every night.</FieldHint>
                                    </div>
                                </div>
                            </SettingsCard>

                            <SettingsCard title="New recordings">
                                <div className="max-w-xl mb-5">
                                    <FieldLabel>Episodes to keep of a series</FieldLabel>
                                    <TextField
                                        type="number"
                                        min={0}
                                        value={serverSettings.dvrDefaultSeriesRetention}
                                        onChange={e => set('dvrDefaultSeriesRetention', parseInt(e.target.value, 10) || 0)}
                                        className="w-32"
                                    />
                                    <FieldHint>0 = keep all. People can change it for each series they record.</FieldHint>
                                </div>

                                <div className="grid grid-cols-2 gap-4 max-w-xl mb-5">
                                    <div>
                                        <FieldLabel>Start early by (seconds)</FieldLabel>
                                        <TextField
                                            type="number"
                                            min={0}
                                            value={serverSettings.dvrPreRollSeconds}
                                            onChange={e => set('dvrPreRollSeconds', parseInt(e.target.value, 10) || 0)}
                                        />
                                        <FieldHint>Usually 120 (2 minutes).</FieldHint>
                                    </div>
                                    <div>
                                        <FieldLabel>End late by (seconds)</FieldLabel>
                                        <TextField
                                            type="number"
                                            min={0}
                                            value={serverSettings.dvrPostRollSeconds}
                                            onChange={e => set('dvrPostRollSeconds', parseInt(e.target.value, 10) || 0)}
                                        />
                                        <FieldHint>Usually 300 (5 minutes), for shows that run over.</FieldHint>
                                    </div>
                                </div>

                                <div className="max-w-xl">
                                    <FieldLabel>When there are not enough tuners</FieldLabel>
                                    <SelectField
                                        value={serverSettings.dvrConflictPolicy}
                                        onChange={e => set('dvrConflictPolicy', e.target.value)}
                                    >
                                        <option value="AlwaysRecord">Record anyway</option>
                                        <option value="DropOldest">Stop the oldest recording</option>
                                        <option value="DropNewest">Skip the new recording</option>
                                    </SelectField>
                                    <FieldHint>
                                        Used when more recordings overlap than the source's limit of streams at once. Sources with no limit are not affected.
                                    </FieldHint>
                                </div>
                            </SettingsCard>

                            <SettingsCard title="After recording">
                                <div className="space-y-2 text-sm text-[var(--vora-text-secondary)]">
                                    <p>
                                        Recordings are converted to MP4 with your{' '}
                                        <a className="text-[var(--vora-accent-text)] hover:text-[var(--vora-accent-active)] hover:underline" href={resolveAdminPath('/admin/settings/playback', serverId)}>
                                            playback settings
                                        </a>
                                        . The original file is deleted once that has worked.
                                    </p>
                                    <p>
                                        If <code className="font-mono text-[var(--vora-text-primary)]">comskip</code> is installed, Vora also finds the commercials so people can skip them.
                                    </p>
                                </div>
                            </SettingsCard>

                            <SettingsCard
                                title="Notifications"
                                description="Shown in the bell at the top of the admin."
                            >
                                <div className="space-y-3">
                                    <WithInfo label="Notify admins when a recording fails" info="Tells every admin when a recording could not be made, for example because the channel stopped or the disk was full.">
                                        <label className="flex items-center gap-3 cursor-pointer select-none">
                                            <Checkbox
                                                checked={serverSettings.dvrNotifyOnFailure}
                                                onChange={e => set('dvrNotifyOnFailure', e.target.checked)}
                                            />
                                            <span className="text-sm text-[var(--vora-text-primary)]">Notify admins when a recording fails</span>
                                        </label>
                                    </WithInfo>
                                    <WithInfo label="Notify admins when storage reaches the warning threshold" info="Warns admins when recordings fill the share of the storage limit set above. It only works with a storage limit above 0, and recording carries on.">
                                        <label className="flex items-center gap-3 cursor-pointer select-none">
                                            <Checkbox
                                                checked={serverSettings.dvrNotifyOnStorageThreshold}
                                                onChange={e => set('dvrNotifyOnStorageThreshold', e.target.checked)}
                                            />
                                            <span className="text-sm text-[var(--vora-text-primary)]">Notify admins when storage reaches the warning threshold</span>
                                        </label>
                                    </WithInfo>
                                </div>
                            </SettingsCard>

                        </div>

                        <Button type="submit" disabled={isSaving} variant="primary">
                            {isSaving ? 'Saving…' : 'Save DVR settings'}
                        </Button>
                    </form>
                )}
            </div>
        </div>
    );
}
