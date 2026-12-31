import FieldLabel from '../Primitives/FieldLabel';
import type { AccessTemplateVM } from '../../../api/Users/accessTemplateService';
import { defaultTemplate } from './accessTemplates';
import { SelectField } from '../../Client/Primitives/Field';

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
            <FieldLabel htmlFor={id} info="A ready-made set of permissions: which libraries the person sees and whether they can use Live TV, record or make requests. Later changes to the template reach everyone on it.">Access template</FieldLabel>
            <SelectField id={id} value={value} onChange={e => onChange(e.target.value)}>
                {!hasDefault && <option value="">No template: every library and the basics</option>}
                {templates.map(t => <option key={t.id} value={t.id}>{t.isDefault ? `${t.name} (default)` : t.name}</option>)}
            </SelectField>
        </div>
    );
}
