import { useNoticeModal } from '../Primitives/NoticeModal';
import FieldLabel from '../Primitives/FieldLabel';
import ScheduleZoneNote from '../Primitives/ScheduleZoneNote';
import { TextField } from '../../Client/Primitives/Field';
import ServerSettingsFormFrame from '../Settings/Server/ServerSettingsFormFrame';
import SettingsCard, { FieldHint } from '../Settings/Server/SettingsCard';
import { useServerSettingsForm } from '../Settings/Server/useServerSettingsForm';

interface LiveTvSettingsProps {
    isRadio: boolean;
    serverId?: string;
}

export default function LiveTvSettings({ isRadio, serverId }: LiveTvSettingsProps) {
    const { noticeModal, showModal } = useNoticeModal();
    const form = useServerSettingsForm(serverId, showModal);
    const { settings, patch } = form;
    if (!settings) return noticeModal;

    return (
        <>
            <ServerSettingsFormFrame form={form}>
                {!isRadio && (
                    <SettingsCard title="Pause and rewind" description="People can pause and rewind live channels. Each channel being watched this way uses a tuner and some of the server's power.">
                        <FieldLabel htmlFor="timeshift-hours">Stop after (hours)</FieldLabel>
                        <TextField
                            id="timeshift-hours"
                            type="number"
                            min={1}
                            max={48}
                            value={settings.timeshiftMaxSessionHours}
                            onChange={e => patch({ timeshiftMaxSessionHours: parseInt(e.target.value, 10) || 6 })}
                            className="max-w-[8rem]"
                        />
                        <FieldHint>Frees the tuner when a TV was left on. A channel nobody is watching any more stops by itself after about 2 minutes. Usually 6, up to 48.</FieldHint>
                    </SettingsCard>
                )}
                <SettingsCard title={isRadio ? 'Check for stations that do not work' : 'Check for channels that do not work'}>
                    <FieldLabel htmlFor="iptv-health-time">Check every night at</FieldLabel>
                    <TextField
                        id="iptv-health-time"
                        type="time"
                        value={settings.iptvHealthCheckTime}
                        onChange={e => patch({ iptvHealthCheckTime: e.target.value })}
                        className="max-w-[10rem]"
                    />
                    <ScheduleZoneNote setIn={settings.timeZonesBySchedule?.iptvHealthCheck} />
                    <FieldHint>Only sources with "Hide channels that do not work" ticked are checked. A channel comes back by itself once it works again. Live TV and Internet Radio share this time.</FieldHint>
                </SettingsCard>
            </ServerSettingsFormFrame>
            {noticeModal}
        </>
    );
}
