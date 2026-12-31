import { useCallback, useEffect, useState } from 'react';
import { clientTemplateService, type AdminTemplateVM } from '../../../../api/System/clientTemplateService';
import { TemplatePreview } from '../../../../components/Admin/Templates/ManifestCard';
import { completeCustomTemplate, findBuiltInTemplate } from '../../../../theme/builtInClientTemplates';
import ChoiceCard from '../../../../components/Admin/Primitives/ChoiceCard';
import SwitchRow from '../../../../components/Admin/Primitives/SwitchRow';
import { resolveAdminPath } from '../../../../components/Admin/Shell/adminNavData';
import { TextField } from '../../../../components/Client/Primitives/Field';
import type { SetupStepProps } from '../setupContext';
import { useStepSaver } from '../setupSaver';
import { CardHeading, FieldLabel, Hint, KeepPlaceLink, SetupCard, StatusMessage, StepHeading } from '../SetupParts';

export function NewFilesStep({ settings, onSettings, content, serverId }: SetupStepProps) {
    return (
        <>
            <StepHeading eyebrow="Basics" title="New files" lead="How Vora notices what you add to your folders, change or delete." />
            <SetupCard>
                <CardHeading title="Folder watching" subtitle="On for every library unless you turn it off there" />
                <p className="text-sm text-[var(--vora-text-secondary)]">
                    Vora watches each library's folders and picks up changes by itself, usually within a minute or so. Some network shares don't report changes, so a nightly scan is a good safety net.
                </p>
            </SetupCard>
            <SetupCard>
                <SwitchRow
                    id="setup-nightly-scan"
                    label="Scan every library once a night"
                    description="Catches anything folder watching missed and refreshes details that changed."
                    checked={settings.enableNightlyScan}
                    onChange={on => onSettings({ enableNightlyScan: on })}
                />
                {settings.enableNightlyScan && (
                    <div className="flex flex-wrap items-end gap-3 border-t border-dashed border-[var(--vora-border-strong)] pt-4">
                        <div className="w-36">
                            <FieldLabel htmlFor="setup-nightly-scan-time">Every night at</FieldLabel>
                            <TextField id="setup-nightly-scan-time" type="time" value={settings.nightlyScanTime} onChange={e => onSettings({ nightlyScanTime: e.target.value })} />
                        </div>
                        <span className="pb-2 text-xs text-[var(--vora-text-muted)]">Time zone: <b className="text-[var(--vora-text-secondary)]">{settings.scheduleTimeZone || 'Server default'}</b></span>
                    </div>
                )}
            </SetupCard>
            {(content.moviesAndShows || content.music) && (
                <Hint>
                    Using Radarr, Sonarr or Lidarr? They can tell Vora the moment a file is ready.{' '}
                    <KeepPlaceLink to={resolveAdminPath('/admin/external-connections/webhooks', serverId)}>Set up a webhook</KeepPlaceLink>
                </Hint>
            )}
        </>
    );
}

const colorsOf = ({ template, manifest }: AdminTemplateVM) => manifest ? completeCustomTemplate(manifest, '') : findBuiltInTemplate(template.id);

export function AppLookStep({ serverId }: SetupStepProps) {
    const [templates, setTemplates] = useState<AdminTemplateVM[] | null>(null);
    const [savedId, setSavedId] = useState('');
    const [chosenId, setChosenId] = useState('');
    const [loadFailed, setLoadFailed] = useState(false);

    useEffect(() => {
        let cancelled = false;
        Promise.all([clientTemplateService.getAdminTemplates(serverId), clientTemplateService.getDefault(serverId)])
            .then(([all, defaultId]) => {
                if (cancelled) return;
                setTemplates(all.filter(t => t.template.isBuiltIn || t.sharing.everyone || t.template.id === defaultId));
                setSavedId(defaultId);
                setChosenId(defaultId);
            })
            .catch(() => { if (!cancelled) setLoadFailed(true); });
        return () => { cancelled = true; };
    }, [serverId]);

    useStepSaver(useCallback(async () => {
        if (chosenId === savedId) return;
        await clientTemplateService.setDefault(chosenId, serverId);
        setSavedId(chosenId);
    }, [chosenId, savedId, serverId]));

    return (
        <>
            <StepHeading eyebrow="Basics" title="Look of the apps" lead="The template every app starts with: its colors, menu and layout. People can pick another one for their own profile." />
            {loadFailed && <StatusMessage tone="error">Couldn't load the templates. You can pick one later under Client Templates.</StatusMessage>}
            {!templates && !loadFailed && <div className="vora-skeleton h-48" />}
            {templates && (
                <div role="radiogroup" aria-label="Template" className="grid gap-2.5 sm:grid-cols-2 xl:grid-cols-3">
                    {templates.map(item => (
                        <ChoiceCard
                            key={item.template.id}
                            selected={chosenId === item.template.id}
                            onSelect={() => setChosenId(item.template.id)}
                            title={item.template.name}
                            description={(
                                <>
                                    <span className="mb-2 block overflow-hidden rounded-md" aria-hidden="true"><TemplatePreview template={item.template} colors={colorsOf(item)} /></span>
                                    {item.template.description}
                                </>
                            )}
                        />
                    ))}
                </div>
            )}
            <Hint>
                You can make your own, and add ones for holidays, under{' '}
                <KeepPlaceLink to={resolveAdminPath('/admin/client-templates', serverId)}>Client Templates</KeepPlaceLink>.
            </Hint>
        </>
    );
}
