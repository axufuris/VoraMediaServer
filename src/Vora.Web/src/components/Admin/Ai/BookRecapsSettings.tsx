import { useEffect, useState } from 'react';
import { systemSettingsAdminService } from '../../../api/System/systemSettingsAdminService';
import Switch from '../../Client/Primitives/Switch';

export default function BookRecapsSettings({ serverId, sentTo }: { serverId?: string; sentTo?: string }) {
    const [isOn, setIsOn] = useState<boolean | null>(null);
    const [saving, setSaving] = useState(false);
    const [problem, setProblem] = useState<string | null>(null);

    useEffect(() => {
        let current = true;
        systemSettingsAdminService.getServerSettings(serverId)
            .then(settings => { if (current) setIsOn(settings.enableBookRecaps); })
            .catch((error: Error) => {
                console.error('The book recap setting could not be loaded', error);
                if (current) setProblem("Couldn't load this setting.");
            });
        return () => { current = false; };
    }, [serverId]);

    const change = async (next: boolean) => {
        setSaving(true);
        setProblem(null);
        try {
            const settings = await systemSettingsAdminService.getServerSettings(serverId);
            await systemSettingsAdminService.updateServerSettings({ ...settings, enableBookRecaps: next }, serverId);
            setIsOn(next);
        } catch (error) {
            console.error('The book recap setting could not be saved', error);
            setProblem("Couldn't save. Try again.");
        } finally {
            setSaving(false);
        }
    };

    return (
        <section className="vora-card flex items-start justify-between gap-6 p-5">
            <div className="min-w-0 flex-1">
                <h2 className="text-[15px] font-semibold text-[var(--vora-text-primary)]">Book recaps</h2>
                <p className="mt-0.5 text-[13px] text-[var(--vora-text-muted)]">
                    Lets readers ask for a recap of an e-book and a list of its characters, up to the page they are on. Each profile has to turn recaps on for itself first.
                </p>
                <p className="mt-2 text-[13px] text-[var(--vora-text-muted)]">
                    What leaves this server: the text of the book up to that page, sent to {sentTo ?? 'the AI connection above'} when a reader asks. It is off until you turn it on. Titles, names, notes and highlights are not sent. A long book is sent once in parts of about 6,000 tokens, and only the new pages after that. A model you run yourself needs room for about 8,000 tokens.
                </p>
                {problem && <p role="alert" className="mt-2 text-xs text-[var(--vora-danger-text)]">{problem}</p>}
            </div>
            <Switch checked={isOn ?? false} onChange={() => void change(!isOn)} disabled={isOn === null || saving} aria-label="Book recaps" />
        </section>
    );
}
