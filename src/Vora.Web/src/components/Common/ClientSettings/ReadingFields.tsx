import Checkbox from '../../Admin/Primitives/Checkbox';
import type { ReadingForm } from './clientSettingsForm';

const SWITCHES: { key: keyof ReadingForm; label: string }[] = [
    { key: 'linkedEditionsShareMarks', label: 'Marking an e-book as read also marks its audiobook, and the other way around' },
    { key: 'autoPlayNextBook', label: 'Play the next audiobook in a series automatically' },
    { key: 'spoilerGuard', label: 'Hide the covers and descriptions of later books and issues in a series until they are reached' },
];

interface ReadingFieldsProps {
    form: ReadingForm;
    onChange: (patch: Partial<ReadingForm>) => void;
}

export default function ReadingFields({ form, onChange }: ReadingFieldsProps) {
    return (
        <div className="flex flex-col gap-4">
            {SWITCHES.map(({ key, label }) => (
                <label key={key} className="flex cursor-pointer items-center gap-3">
                    <Checkbox checked={form[key]} onChange={event => onChange({ [key]: event.target.checked })} />
                    <span className="text-[var(--vora-text-primary)]">{label}</span>
                </label>
            ))}
        </div>
    );
}
