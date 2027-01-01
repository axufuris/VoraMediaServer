import { useEffect, useState, useCallback } from 'react';
import { useParams } from 'react-router-dom';
import { systemSettingsAdminService, type ServerSettings } from '../../../api/System/systemSettingsAdminService';
import { musicService } from '../../../api/Music/musicService';
import FeatureToggle from '../../../components/Admin/Features/FeatureToggle';
import AiPlaylistsSettings from '../../../components/Admin/Features/AiPlaylistsSettings';
import PageHeader from '../../../components/Admin/Primitives/PageHeader';
import { useDialog } from '../../../dialogs';
import FieldLabel from '../../../components/Admin/Primitives/FieldLabel';
import { browserTimeZone } from '../../../utils/serverSettingOptions';
import { isOwnTimeZone, timeZoneLabel } from '../../../utils/scheduleTimeZones';
import Button from '../../../components/Client/Primitives/Button';
import { SelectField, TextField } from '../../../components/Client/Primitives/Field';
import Checkbox from '../../../components/Admin/Primitives/Checkbox';
import { CARD_COLUMNS } from '../../../components/Admin/Primitives/wideLayout';

function FieldHint({ children }: { children: React.ReactNode }) {
    return <p className="text-xs text-[var(--vora-text-muted)] mt-1.5">{children}</p>;
}

const inMyTimeZone = (settings: ServerSettings) => ({ ...settings.timeZonesBySchedule, musicMixes: browserTimeZone() ?? undefined });

export default function ForYouPage() {
    const { serverId } = useParams<{ serverId?: string }>();
    const dialog = useDialog();
    const [serverSettings, setServerSettings] = useState<ServerSettings | null>(null);
    // What the server has, as opposed to what is being edited: the AI playlists
    // card reports on this, and re-checks whenever a save changes it.
    const [savedSettings, setSavedSettings] = useState<ServerSettings | null>(null);
    const [isSaving, setIsSaving] = useState(false);
    const mixZone = serverSettings?.timeZonesBySchedule?.musicMixes;

    const loadServerSettings = useCallback(async () => {
        try {
            const data = await systemSettingsAdminService.getServerSettings(serverId);
            setServerSettings(data);
            setSavedSettings(data);
        } catch {
            dialog.alert('Failed to load server settings.');
        }
    }, [serverId, dialog]);

    useEffect(() => {
        loadServerSettings();
    }, [loadServerSettings]);

    const handleSave = async (e: React.SyntheticEvent) => {
        e.preventDefault();
        if (!serverSettings) return;
        setIsSaving(true);
        try {
            await systemSettingsAdminService.updateServerSettings(serverSettings, serverId);
            setSavedSettings(serverSettings);
            await dialog.alert('Recommendation settings saved.');
        } catch {
            await dialog.alert('Failed to save settings.');
        } finally {
            setIsSaving(false);
        }
    };

    const regenerateNow = async () => {
        try {
            await musicService.refreshRecommendations(serverId);
            await dialog.alert('Mix regeneration started. Mixes will appear shortly.');
        } catch {
            await dialog.alert('Failed to start mix regeneration.');
        }
    };

    return (
        <div data-vora-page="">
            <PageHeader
                title="For You"
                description="Suggestions and music mixes made for each profile."
            />

            <div className="px-8 max-md:px-4 pt-6 pb-10">
                <FeatureToggle
                    featureKey="forYou"
                    label="Enable For You"
                    description="Suggests movies, shows and music each person may like. When it is off, For You is gone from every app. You can still change the settings below."
                    serverId={serverId}
                />

                <section>
                        <p className="text-sm text-[var(--vora-text-muted)] mb-4">
                            Music mixes Vora makes for each profile from what they listen to. They are made even while For You is off, unless you turn them off here.
                        </p>

                        {!serverSettings ? (
                            <div className="vora-skeleton h-48" />
                        ) : (
                            <form onSubmit={handleSave} className="space-y-6">
                                <div className={CARD_COLUMNS}>
                                    <section className="vora-card p-6">
                                        <h3 className="text-base font-semibold text-[var(--vora-text-primary)] mb-4 flex items-center gap-2">
                                            <Checkbox
                                                checked={serverSettings.enableDailyMixes}
                                                onChange={e => setServerSettings({ ...serverSettings, enableDailyMixes: e.target.checked })}
                                            />
                                            Daily Mixes
                                        </h3>
                                        <div className={`pl-6 space-y-4 ${!serverSettings.enableDailyMixes ? 'opacity-50' : ''}`}>
                                            <div>
                                                <FieldLabel>Make new mixes</FieldLabel>
                                                <SelectField
                                                    value={serverSettings.dailyMixSchedule}
                                                    onChange={e => setServerSettings({ ...serverSettings, dailyMixSchedule: e.target.value, timeZonesBySchedule: inMyTimeZone(serverSettings) })}
                                                    disabled={!serverSettings.enableDailyMixes}
                                                    className="max-w-md"
                                                >
                                                    <option value="Daily3am">Every night at 3 AM</option>
                                                    <option value="DailyMidnight">Every night at midnight</option>
                                                    <option value="Daily6am">Every morning at 6 AM</option>
                                                    <option value="Every12Hours">Every 12 hours</option>
                                                    <option value="Every6Hours">Every 6 hours</option>
                                                    <option value="WeeklySunday3am">Weekly (Sunday 3 AM)</option>
                                                    <option value="ManualOnly">Only when I press the button</option>
                                                </SelectField>
                                                {/\d+am|Midnight/.test(serverSettings.dailyMixSchedule) && mixZone && !isOwnTimeZone(mixZone) && (
                                                    <p className="mt-1.5 text-xs text-[var(--vora-text-muted)]">
                                                        That is the time in {timeZoneLabel(mixZone)}.{' '}
                                                        <Button type="button" variant="link" onClick={() => setServerSettings({ ...serverSettings, timeZonesBySchedule: inMyTimeZone(serverSettings) })}>Use my time zone</Button>
                                                    </p>
                                                )}
                                                <FieldHint>The button below makes them now.</FieldHint>
                                            </div>
                                            <div className="grid grid-cols-2 gap-4 max-w-md">
                                                <div>
                                                    <FieldLabel info="The most daily mixes each profile gets. Someone who listens to only a few kinds of music may get fewer.">Mixes per profile</FieldLabel>
                                                    <TextField
                                                        type="number"
                                                        min={1}
                                                        max={12}
                                                        value={serverSettings.dailyMixCount}
                                                        onChange={e => setServerSettings({ ...serverSettings, dailyMixCount: parseInt(e.target.value, 10) || 6 })}
                                                        disabled={!serverSettings.enableDailyMixes}
                                                    />
                                                </div>
                                                <div>
                                                    <FieldLabel info="How many songs Vora puts in each mix. A small library may not fill a large number.">Songs per mix</FieldLabel>
                                                    <TextField
                                                        type="number"
                                                        min={10}
                                                        max={200}
                                                        value={serverSettings.dailyMixSize}
                                                        onChange={e => setServerSettings({ ...serverSettings, dailyMixSize: parseInt(e.target.value, 10) || 50 })}
                                                        disabled={!serverSettings.enableDailyMixes}
                                                    />
                                                </div>
                                                <div>
                                                    <FieldLabel>Change each time (%)</FieldLabel>
                                                    <TextField
                                                        type="number"
                                                        min={0}
                                                        max={100}
                                                        value={serverSettings.dailyMixDriftPercent}
                                                        onChange={e => setServerSettings({ ...serverSettings, dailyMixDriftPercent: parseInt(e.target.value, 10) || 20 })}
                                                        disabled={!serverSettings.enableDailyMixes}
                                                    />
                                                    <FieldHint>How much of a mix is new songs each time.</FieldHint>
                                                </div>
                                                <div>
                                                    <FieldLabel>Plays needed first</FieldLabel>
                                                    <TextField
                                                        type="number"
                                                        min={0}
                                                        value={serverSettings.dailyMixMinPlays}
                                                        onChange={e => setServerSettings({ ...serverSettings, dailyMixMinPlays: parseInt(e.target.value, 10) || 50 })}
                                                        disabled={!serverSettings.enableDailyMixes}
                                                    />
                                                    <FieldHint>How much a profile has to listen to before it gets mixes.</FieldHint>
                                                </div>
                                            </div>
                                            <div className="flex items-center gap-3 pt-1">
                                                <Button
                                                    type="button"
                                                    onClick={regenerateNow}
                                                    disabled={!serverSettings.enableDailyMixes}
                                                    size="xs"
                                                >
                                                    Make new mixes now
                                                </Button>
                                                {serverSettings.dailyMixLastRefreshedAt && (
                                                    <span className="text-xs text-[var(--vora-text-muted)]">
                                                        Last refreshed: {new Date(serverSettings.dailyMixLastRefreshedAt).toLocaleString()}
                                                    </span>
                                                )}
                                            </div>
                                        </div>
                                    </section>

                                    <section className="vora-card p-6">
                                        <h3 className="text-base font-semibold text-[var(--vora-text-primary)] mb-2 flex items-center gap-2">
                                            <Checkbox
                                                checked={serverSettings.enableWeeklyMixes}
                                                onChange={e => setServerSettings({ ...serverSettings, enableWeeklyMixes: e.target.checked })}
                                            />
                                            Weekly Mixes
                                        </h3>
                                        <p className="text-sm text-[var(--vora-text-muted)] pl-6">
                                            A mix of songs a person has not played much, and four for a mood (Focus, Energetic, Chill and Late Night), made once a week.
                                        </p>
                                        {serverSettings.weeklyMixLastRefreshedAt && (
                                            <span className="text-xs text-[var(--vora-text-muted)] pl-6 block mt-2">
                                                Last refreshed: {new Date(serverSettings.weeklyMixLastRefreshedAt).toLocaleString()}
                                            </span>
                                        )}
                                    </section>

                                    <AiPlaylistsSettings serverSettings={serverSettings} savedSettings={savedSettings ?? serverSettings} onChange={setServerSettings} serverId={serverId} />

                                </div>

                                <Button type="submit" disabled={isSaving} variant="primary">
                                    {isSaving ? 'Saving…' : 'Save changes'}
                                </Button>
                            </form>
                        )}
                    </section>
            </div>
        </div>
    );
}
