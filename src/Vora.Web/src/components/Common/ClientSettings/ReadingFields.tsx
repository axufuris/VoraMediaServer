import Checkbox from '../../Admin/Primitives/Checkbox';
import type { ReadingForm } from './clientSettingsForm';

interface ReadingFieldsProps {
    form: ReadingForm;
    onChange: (patch: Partial<ReadingForm>) => void;
}

export default function ReadingFields({ form, onChange }: ReadingFieldsProps) {
    return (
        <label className="flex cursor-pointer items-center gap-3">
            <Checkbox checked={form.spoilerGuard} onChange={event => onChange({ spoilerGuard: event.target.checked })} />
            <span className="text-[var(--vora-text-primary)]">Hide the covers and descriptions of later books and issues in a series I have started</span>
        </label>
    );
}
