import { useNoticeModal } from '../../Primitives/NoticeModal';
import CheckboxRow from '../../Primitives/CheckboxRow';
import FieldLabel from '../../Primitives/FieldLabel';
import { TextField } from '../../../Client/Primitives/Field';
import ServerSettingsFormFrame from './ServerSettingsFormFrame';
import SettingsCard from './SettingsCard';
import { useServerSettingsForm } from './useServerSettingsForm';

export default function TrashRetentionSettings({ serverId }: { serverId?: string }) {
    const { noticeModal, showModal } = useNoticeModal();
    const form = useServerSettingsForm(serverId, showModal);
    const { settings, patch } = form;
    if (!settings) return noticeModal;

    return (
        <>
            <ServerSettingsFormFrame form={form}>
                <SettingsCard title="Emptying the trash">
                    <CheckboxRow
                        checked={settings.enableTrashAutoPurge}
                        onChange={enableTrashAutoPurge => patch({ enableTrashAutoPurge })}
                        label="Delete titles that stay missing"
                        hint="Turn it off to keep missing titles here until you delete them yourself."
                    />
                    <div className="mt-4 pl-7">
                        <FieldLabel htmlFor="trash-days">Delete after (days)</FieldLabel>
                        <TextField
                            id="trash-days"
                            type="number"
                            min={1}
                            value={settings.missingMediaRetentionDays}
                            onChange={e => patch({ missingMediaRetentionDays: parseInt(e.target.value) || 0 })}
                            disabled={!settings.enableTrashAutoPurge}
                            className="max-w-[8rem]"
                        />
                    </div>
                </SettingsCard>
            </ServerSettingsFormFrame>
            {noticeModal}
        </>
    );
}
