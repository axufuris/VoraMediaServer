import { useEffect, useState, type ReactNode } from 'react';
import { systemSettingsAdminService, type ServerSettings } from '../../../api/System/systemSettingsAdminService';
import Switch from '../../Client/Primitives/Switch';

interface BookAiSwitchProps {
    setting: 'enableBookRecaps' | 'enableBookTranslation';
    title: string;
    serverId?: string;
    children: ReactNode;
}

export default function BookAiSwitch({ setting, title, serverId, children }: BookAiSwitchProps) {
    const [isOn, setIsOn] = useState<boolean | null>(null);
    const [saving, setSaving] = useState(false);
    const [problem, setProblem] = useState<string | null>(null);

    useEffect(() => {
        let current = true;
        systemSettingsAdminService.getServerSettings(serverId)
            .then(settings => { if (current) setIsOn(settings[setting]); })
            .catch((error: Error) => {
                console.error(`The setting ${setting} could not be loaded`, error);
                if (current) setProblem("Couldn't load this setting.");
            });
        return () => { current = false; };
    }, [serverId, setting]);

    const change = async (next: boolean) => {
        setSaving(true);
        setProblem(null);
        try {
            const settings: ServerSettings = await systemSettingsAdminService.getServerSettings(serverId);
            await systemSettingsAdminService.updateServerSettings({ ...settings, [setting]: next }, serverId);
            setIsOn(next);
        } catch (error) {
            console.error(`The setting ${setting} could not be saved`, error);
            setProblem("Couldn't save. Try again.");
        } finally {
            setSaving(false);
        }
    };

    return (
        <section className="vora-card flex items-start justify-between gap-6 p-5">
            <div className="min-w-0 flex-1">
                <h2 className="text-[15px] font-semibold text-[var(--vora-text-primary)]">{title}</h2>
                <div className="mt-0.5 flex flex-col gap-2 text-[13px] text-[var(--vora-text-muted)]">{children}</div>
                {problem && <p role="alert" className="mt-2 text-xs text-[var(--vora-danger-text)]">{problem}</p>}
            </div>
            <Switch checked={isOn ?? false} onChange={() => void change(!isOn)} disabled={isOn === null || saving} aria-label={title} />
        </section>
    );
}
