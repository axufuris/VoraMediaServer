import { useCallback, useEffect, useState } from 'react';
import { readAlongService } from '../../../../api/Books/readAlongService';
import { systemSettingsAdminService } from '../../../../api/System/systemSettingsAdminService';
import SwitchRow from '../../../../components/Admin/Primitives/SwitchRow';
import { resolveAdminPath } from '../../../../components/Admin/Shell/adminNavData';
import { SelectField } from '../../../../components/Client/Primitives/Field';
import BuiltInSource from '../BuiltInSource';
import { PLUGIN_FIELDS, findPlugin, type SetupStepProps } from '../setupContext';
import SetupPluginCard from '../SetupPluginCard';
import { useStepSaver } from '../setupSaver';
import { FieldLabel, Hint, KeepPlaceLink, SetupCard, StatusMessage, StepHeading, WhyNote } from '../SetupParts';

const GROUP = 'Books & comics';
const AUDNEXUS = 'audnexus_books';

const AUDIBLE_STORES: [string, string][] = [
    ['us', 'United States'], ['uk', 'United Kingdom'], ['ca', 'Canada'], ['au', 'Australia'], ['de', 'Germany'],
    ['fr', 'France'], ['es', 'Spain'], ['it', 'Italy'], ['in', 'India'], ['jp', 'Japan'],
];

function AudibleStorePicker({ serverId }: { serverId?: string }) {
    const [saved, setSaved] = useState<string | null>(null);
    const [store, setStore] = useState('us');
    const [loadFailed, setLoadFailed] = useState(false);

    useEffect(() => {
        let cancelled = false;
        systemSettingsAdminService.getPluginSettings(AUDNEXUS, serverId)
            .then(fields => {
                if (cancelled) return;
                const region = fields.find(f => f.key === 'region')?.value || 'us';
                setSaved(region);
                setStore(region);
            })
            .catch(() => { if (!cancelled) setLoadFailed(true); });
        return () => { cancelled = true; };
    }, [serverId]);

    useStepSaver(useCallback(async () => {
        if (saved === null || store === saved) return;
        await systemSettingsAdminService.updatePluginSettings(AUDNEXUS, { region: store }, serverId);
        setSaved(store);
    }, [saved, store, serverId]));

    if (loadFailed) return <StatusMessage tone="error">Couldn't load the Audible store. You can pick it later under Plugins.</StatusMessage>;
    return (
        <div>
            <FieldLabel htmlFor="setup-audible-store">Audible store</FieldLabel>
            <SelectField id="setup-audible-store" className="max-w-sm" value={store} disabled={saved === null} onChange={e => setStore(e.target.value)}>
                {AUDIBLE_STORES.map(([code, label]) => <option key={code} value={code}>{label}</option>)}
            </SelectField>
            <Hint>Pick the country most of your audiobooks come from. A title sold only in another store isn't found.</Hint>
        </div>
    );
}

export function BookInfoStep({ plugins, serverId, content }: SetupStepProps) {
    return (
        <>
            <StepHeading eyebrow={GROUP} title="Book info" lead="Vora reads the details inside your files first. Two free catalogs fill in what's missing, such as covers, descriptions, series and authors." />
            <BuiltInSource plugin={findPlugin(plugins, 'openlibrary_books')} title="Open Library" subtitle={content.ebooks && content.audiobooks ? 'Details and covers for e-books and audiobooks' : content.ebooks ? 'Details and covers for e-books' : 'Details and covers for audiobooks'} />
            {content.audiobooks && (
                <BuiltInSource plugin={findPlugin(plugins, AUDNEXUS)} title="Audnexus" subtitle="Narrators, chapters and covers from Audible's catalog">
                    <AudibleStorePicker serverId={serverId} />
                </BuiltInSource>
            )}
            <Hint>
                Want people to ask for books you don't have? Connect a request server for them under{' '}
                <KeepPlaceLink to={resolveAdminPath('/admin/requests/servers', serverId)}>Requests → Request Servers</KeepPlaceLink>.
            </Hint>
        </>
    );
}

export function ComicInfoStep({ plugins, onPluginsChanged, serverId }: SetupStepProps) {
    return (
        <>
            <StepHeading eyebrow={GROUP} title="Comic info" lead="Metron and Comic Vine know the series, issues, writers, artists and covers of comics. Both are free, and both need an account of your own." />
            <WhyNote>
                <b className="font-semibold text-[var(--vora-text-primary)]">Without either,</b> comics still work. They keep their file names and the details stored in the files.{' '}
                <b className="font-semibold text-[var(--vora-text-primary)]">If you only set up one, use Metron:</b> it also gives age ratings, which decide what a restricted profile can open.
            </WhyNote>
            <SetupPluginCard pluginId="metron_comics" title="Metron" subtitle="Series, issues, creators, covers and age ratings" recommended="Recommended" fieldKeys={PLUGIN_FIELDS.metron} plugin={findPlugin(plugins, 'metron_comics')} serverId={serverId} onChanged={onPluginsChanged} />
            <SetupPluginCard pluginId="comicvine_comics" title="Comic Vine" subtitle="Used for series Metron doesn't have" fieldKeys={PLUGIN_FIELDS.comicVine} plugin={findPlugin(plugins, 'comicvine_comics')} serverId={serverId} onChanged={onPluginsChanged} />
            <Hint>Both limit how much a server may ask, so a large library fills in over hours or days. Vora carries on by itself.</Hint>
        </>
    );
}

export function ReadAlongStep({ serverId }: SetupStepProps) {
    const [saved, setSaved] = useState<{ isOn: boolean; model: string; canListen: boolean } | null>(null);
    const [isOn, setIsOn] = useState(false);
    const [loadFailed, setLoadFailed] = useState(false);

    useEffect(() => {
        let cancelled = false;
        readAlongService.getOverview(serverId)
            .then(overview => {
                if (cancelled) return;
                setSaved(overview);
                setIsOn(overview.isOn);
            })
            .catch(() => { if (!cancelled) setLoadFailed(true); });
        return () => { cancelled = true; };
    }, [serverId]);

    useStepSaver(useCallback(async () => {
        if (!saved || isOn === saved.isOn) return;
        setSaved(await readAlongService.saveSettings(isOn, saved.model, serverId));
    }, [saved, isOn, serverId]));

    return (
        <>
            <StepHeading eyebrow={GROUP} title="Read-along" lead="For books you have as both an e-book and an audiobook: the words light up while the narrator reads them, and people can switch between reading and listening without losing their place." />
            {loadFailed && <StatusMessage tone="error">Couldn't load the read-along settings. You can turn it on later under Read-Along.</StatusMessage>}
            {!saved && !loadFailed && <div className="vora-skeleton h-24" />}
            {saved && (
                <SetupCard>
                    <SwitchRow
                        id="setup-read-along"
                        label="Make read-along for books in both formats"
                        description="Off by default. Vora listens to each audiobook once to find out when every sentence is spoken. Nothing leaves your own machines."
                        checked={isOn}
                        onChange={setIsOn}
                    />
                    {!saved.canListen && <StatusMessage tone="info">This server can't listen to audiobooks, because whisper.cpp isn't installed. It comes with the Docker image.</StatusMessage>}
                </SetupCard>
            )}
            <WhyNote>It keeps the processor busy, and a long audiobook can take hours. It runs in the background and waits while someone is watching.</WhyNote>
            <Hint>
                How carefully it listens, and Vora's own reading voices, are under{' '}
                <KeepPlaceLink to={resolveAdminPath('/admin/read-along', serverId)}>Read-Along</KeepPlaceLink>.
            </Hint>
        </>
    );
}

export function ReadingAppsStep({ features, onFeatures, serverId, content }: SetupStepProps) {
    return (
        <>
            <StepHeading eyebrow={GROUP} title="Reading apps" lead="Vora has its own readers. People who prefer another app, or read on an e-reader with KOReader, can open this server's books and comics there too." />
            <SetupCard>
                <SwitchRow
                    id="setup-reading-apps"
                    label="Allow reading apps"
                    description="Off by default. Each person makes their own key in their settings, and it opens only what their profile may see. KOReader also keeps their place in step with Vora."
                    checked={features.readerApps}
                    onChange={on => onFeatures({ readerApps: on })}
                />
            </SetupCard>
            {content.ebooks && features.readerApps && (
                <WhyNote>
                    These apps download an e-book whole, so they list e-books only for accounts with <b className="font-semibold text-[var(--vora-text-primary)]">Allow book downloads</b>. It is off for new accounts. Turn it on under{' '}
                    <KeepPlaceLink to={resolveAdminPath('/admin/users', serverId)}>Users & Access</KeepPlaceLink>.
                </WhyNote>
            )}
        </>
    );
}
