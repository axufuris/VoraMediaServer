import type { AccessTemplateVM } from '../../../api/Users/accessTemplateService';
import { defaultTemplate } from './accessTemplates';

interface TemplatePickerProps {
    id: string;
    templates: AccessTemplateVM[];
    value: string;
    onChange: (templateId: string) => void;
    className?: string;
}

// The template a new account starts on. With a default template every new account takes
// one, so "none" is only offered while there is no default: the server falls back to the
// default when nothing is picked.
export default function TemplatePicker({ id, templates, value, onChange, className }: TemplatePickerProps) {
    if (templates.length === 0) return null;
    const hasDefault = defaultTemplate(templates) !== null;
    return (
        <div className={className}>
            <label htmlFor={id} className="block text-xs font-bold uppercase tracking-widest text-[var(--vora-text-muted)] mb-1.5">Access template</label>
            <select id={id} value={value} onChange={e => onChange(e.target.value)} className="vora-input w-full cursor-pointer">
                {!hasDefault && <option value="">No template: every library, nothing else</option>}
                {templates.map(t => <option key={t.id} value={t.id}>{t.isDefault ? `${t.name} (default)` : t.name}</option>)}
            </select>
        </div>
    );
}
