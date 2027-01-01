import { useWindowsInstall } from '../../../../hooks/useWindowsInstall';
import { METADATA_LANGUAGES, SCHEDULE_TIME_ZONES } from '../../../../utils/serverSettingOptions';
import { SelectField, TextField } from '../../../Client/Primitives/Field';
import CheckboxRow from '../../Primitives/CheckboxRow';
import FieldLabel from '../../Primitives/FieldLabel';
import SettingsCard, { FieldHint } from './SettingsCard';
import type { ServerSettingsSectionProps } from './useServerSettingsForm';

export default function GeneralSettings({ settings, patch, serverId }: ServerSettingsSectionProps) {
    const windowsInstall = useWindowsInstall(serverId);
    return (
        <>
            <SettingsCard title="This server">
                <FieldLabel htmlFor="server-name">Server name</FieldLabel>
                <TextField
                    id="server-name"
                    type="text"
                    value={settings.serverName || ''}
                    onChange={e => patch({ serverName: e.target.value })}
                    className="max-w-md"
                    placeholder="Vora Server"
                />
                <FieldHint>What people see for this server in every Vora app.</FieldHint>
                <div className="mt-6">
                    <CheckboxRow
                        checked={settings.lanDiscoveryEnabled ?? true}
                        onChange={v => patch({ lanDiscoveryEnabled: v })}
                        label="Let Vora apps on this network find the server"
                    />
                    <FieldHint>
                        A TV app signing in lists the Vora servers on its network, so nobody has to type an address.
                        The server answers those apps on UDP port 7360, and only apps on your own network. In Docker,
                        publish 7360/udp (or use host networking) for apps to find it. Apps can still be given the
                        address by hand when this is off.
                    </FieldHint>
                </div>
            </SettingsCard>

            <SettingsCard title="Language for titles and descriptions">
                <FieldLabel htmlFor="metadata-language">Language</FieldLabel>
                <SelectField
                    id="metadata-language"
                    value={settings.metadataLanguage || 'eng'}
                    onChange={e => patch({ metadataLanguage: e.target.value })}
                    className="w-56"
                >
                    {METADATA_LANGUAGES.map(([code, label]) => <option key={code} value={code}>{label}</option>)}
                </SelectField>
                <FieldHint>The language Vora asks TMDB and TVDB for. A title with no translation keeps its original one. It applies to anything added or refreshed from now on.</FieldHint>
            </SettingsCard>

            <SettingsCard title="Time zone">
                <FieldLabel htmlFor="schedule-time-zone">Time zone for schedules</FieldLabel>
                <SelectField
                    id="schedule-time-zone"
                    value={settings.scheduleTimeZone || ''}
                    onChange={e => patch({ scheduleTimeZone: e.target.value })}
                    className="max-w-md"
                >
                    <option value="">{windowsInstall ? "Server default (this PC's time zone)" : 'Server default (container clock)'}</option>
                    {SCHEDULE_TIME_ZONES.map(tz => (
                        <option key={tz} value={tz}>{tz}</option>
                    ))}
                </SelectField>
                {windowsInstall ? (
                <FieldHint>
                    The clock every scheduled job follows: the nightly scan, finding intros and credits, thumbnails,
                    Live TV updates, poster overlays and backups, and the allowed hours of profiles. The server default is this PC's own time zone,
                    from Windows' date and time settings.
                </FieldHint>
                ) : (
                <FieldHint>
                    The clock every scheduled job follows: the nightly scan, finding intros and credits, thumbnails,
                    Live TV updates, poster overlays and backups, and the allowed hours of profiles. Pick your own time zone here. A container runs on
                    {' '}<strong>UTC</strong> unless it was given a time zone, so on the server default "02:00" may not mean
                    2am where you are. This setting wins over <code>TZ</code> on the container.
                </FieldHint>
                )}
            </SettingsCard>
        </>
    );
}
