import { useEffect, useState } from 'react';
import { profileService } from '../../../api/Users/profileService';
import { readingFormFrom, type ReadingForm } from '../../../components/Common/ClientSettings/clientSettingsForm';
import ReadingFields from '../../../components/Common/ClientSettings/ReadingFields';
import Button from '../../../components/Client/Primitives/Button';
import { useDialog } from '../../../dialogs';
import { errorDetail } from '../../../utils/apiError';

export default function ReadingSection({ serverId }: { serverId?: string }) {
    const dialog = useDialog();
    const [form, setForm] = useState<ReadingForm | null>(null);
    const [dirty, setDirty] = useState(false);
    const [saving, setSaving] = useState(false);

    useEffect(() => {
        let current = true;
        profileService.getMyReadingPreferences(serverId)
            .then(preferences => { if (current) setForm(readingFormFrom(preferences)); })
            .catch(error => console.error('Failed to load the reading settings', error));
        return () => { current = false; };
    }, [serverId]);

    if (!form) return null;

    const save = async () => {
        setSaving(true);
        try {
            setForm(readingFormFrom(await profileService.saveMyReadingPreferences(form, serverId)));
            setDirty(false);
        } catch (error) {
            await dialog.alert(errorDetail(error, 'Could not save your reading settings'));
        } finally {
            setSaving(false);
        }
    };

    return (
        <section className="vora-card p-6">
            <h2 className="m-0 mb-1 text-base font-semibold text-[var(--vora-text-primary)]">Reading</h2>
            <p className="m-0 mb-5 text-sm text-[var(--vora-text-muted)]">
                How finished books are marked, what happens when an audiobook ends, and what a series shows before you get there. A series you haven&apos;t started always shows everything.
            </p>
            <ReadingFields form={form} onChange={patch => { setForm({ ...form, ...patch }); setDirty(true); }} />
            <div className="mt-5 flex justify-end">
                <Button variant="primary" type="button" onClick={save} disabled={saving || !dirty}>{saving ? 'Saving…' : 'Save'}</Button>
            </div>
        </section>
    );
}
