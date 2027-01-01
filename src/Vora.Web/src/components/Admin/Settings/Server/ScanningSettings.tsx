import { libraryAdminService } from '../../../../api/Media/libraryAdminService';
import { SelectField, TextArea, TextField } from '../../../Client/Primitives/Field';
import Button from '../../../Client/Primitives/Button';
import Checkbox from '../../Primitives/Checkbox';
import FieldLabel from '../../Primitives/FieldLabel';
import ScheduleZoneNote from '../../Primitives/ScheduleZoneNote';
import SettingsCard, { FieldHint } from './SettingsCard';
import type { ServerSettingsSectionProps } from './useServerSettingsForm';

interface ScanningSettingsProps extends ServerSettingsSectionProps {
    scanners: { id: string; name: string }[];
}

export default function ScanningSettings({ settings, patch, serverId, showModal, scanners }: ScanningSettingsProps) {
    return (
        <>
            <SettingsCard
                title="Scan every night"
                headingControl={
                    <Checkbox
                        checked={settings.enableNightlyScan}
                        onChange={e => patch({ enableNightlyScan: e.target.checked })}
                    />
                }
            >
                <div className="pl-7">
                    <FieldLabel>Time</FieldLabel>
                    <TextField
                        type="time"
                        value={settings.nightlyScanTime}
                        onChange={e => patch({ nightlyScanTime: e.target.value })}
                        disabled={!settings.enableNightlyScan}
                        className="w-auto"
                    />
                    <ScheduleZoneNote setIn={settings.timeZonesBySchedule?.nightlyScan} />
                    <FieldHint>Looks for new and removed files in every library and refreshes details.</FieldHint>
                </div>
            </SettingsCard>

            <SettingsCard title="Watch folders for new files">
                <div className="space-y-4">
                    <div>
                        <FieldLabel>How to watch</FieldLabel>
                        <SelectField
                            value={settings.folderWatcherProviderId}
                            onChange={e => patch({ folderWatcherProviderId: e.target.value })}
                            className="max-w-md"
                        >
                            <option value="native_watcher">Instant (drives in this machine only)</option>
                            <option value="polling_watcher">Check regularly (works with network shares and Docker)</option>
                        </SelectField>
                        <FieldHint>Each library has its own switch for this under Libraries → Manage. Whichever you pick, watched libraries are also checked once an hour for files replaced under the same name.</FieldHint>
                    </div>
                    {settings.folderWatcherProviderId === 'polling_watcher' && (
                        <div className="pt-2">
                            <FieldLabel>Check every (seconds)</FieldLabel>
                            <TextField
                                type="number"
                                min={10}
                                value={settings.folderWatcherPollingInterval}
                                onChange={e => patch({ folderWatcherPollingInterval: parseInt(e.target.value) || 30 })}
                                className="w-32"
                            />
                            <FieldHint>How often Vora lists the library folders for new, removed and replaced files. A file still being copied waits until it stops changing.</FieldHint>
                        </div>
                    )}
                </div>
            </SettingsCard>

            <SettingsCard title="Folders to skip">
                <FieldLabel>Folder names</FieldLabel>
                <TextArea
                    value={(settings.scanIgnoredFolders || []).join('\n')}
                    onChange={e => patch({ scanIgnoredFolders: e.target.value.split('\n') })}
                    rows={4}
                    placeholder=".recycle"
                />
                <FieldHint>One name per line. A folder with that name, and everything in it, is skipped in every library. Useful for recycle bins and download folders. Capital letters don't matter.</FieldHint>
            </SettingsCard>

            <SettingsCard
                title="More artwork from TVDB"
                headingControl={
                    <Checkbox
                        checked={settings.resolveMovieTvdbIds}
                        onChange={e => patch({ resolveMovieTvdbIds: e.target.checked })}
                    />
                }
            >
                <div className="pl-7">
                    <FieldHint>
                        Finds each movie on TVDB so its posters and backdrops can be offered too. It needs the TVDB plugin set up, and TVDB doesn't know every movie. TV shows get this without it.
                    </FieldHint>
                    {settings.resolveMovieTvdbIds && (
                        <div className="mt-4">
                            <Button
                                type="button"
                                onClick={async () => {
                                    try {
                                        await libraryAdminService.resolveTvdbIds(serverId);
                                        showModal('Task queued', 'Looking up movies and shows on TVDB. Follow it under Tasks & Logs.');
                                    } catch {
                                        showModal('Failed', 'Could not start the TVDB lookup.', true);
                                    }
                                }}
                            >
                                Look up movies and shows I already have
                            </Button>
                            <FieldHint>Only needed once. New titles are looked up when they are added.</FieldHint>
                        </div>
                    )}
                </div>
            </SettingsCard>

            {scanners.length > 1 && (
                <SettingsCard title="Scanner">
                    <FieldLabel>Scanner plugin</FieldLabel>
                    <SelectField
                        value={settings.localMediaScannerProviderId}
                        onChange={e => patch({ localMediaScannerProviderId: e.target.value })}
                        className="max-w-md"
                    >
                        {scanners.map(s => <option key={s.id} value={s.id}>{s.name}</option>)}
                    </SelectField>
                    <FieldHint>The plugin that reads your files and folders.</FieldHint>
                </SettingsCard>
            )}
        </>
    );
}
