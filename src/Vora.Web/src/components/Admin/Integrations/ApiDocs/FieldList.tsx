import { useId, useState } from 'react';
import Button from '../../../Client/Primitives/Button';
import type { ApiField } from './apiCalls';

type ListedField = ApiField & { required?: boolean };

interface FieldListProps {
    label: string;
    fields: ListedField[];
    /** Names of fields whose own fields are shown from the start. */
    openFields?: string[];
}

export default function FieldList({ label, fields, openFields = [] }: FieldListProps) {
    return (
        <ul aria-label={label} className="divide-y divide-[var(--vora-border-subtle)]">
            {fields.map(field => <FieldRow key={field.name} field={field} startsOpen={openFields.includes(field.name)} />)}
        </ul>
    );
}

function FieldRow({ field, startsOpen }: { field: ListedField; startsOpen: boolean }) {
    const [isOpen, setIsOpen] = useState(startsOpen);
    const nestedId = useId();

    return (
        <li className="py-2.5">
            <div className="flex flex-wrap items-baseline gap-x-2 gap-y-1">
                <code className="font-mono text-xs font-semibold text-[var(--vora-text-primary)] [overflow-wrap:anywhere]">{field.name}</code>
                <span className="text-xs text-[var(--vora-text-muted)]">
                    {field.type}{field.canBeEmpty && ', can be empty'}
                </span>
                {field.required && <span className="text-xs font-semibold text-[var(--vora-warning-text)]">Required</span>}
            </div>
            {field.description && <p className="mt-0.5 max-w-prose text-sm text-[var(--vora-text-secondary)]">{field.description}</p>}
            {field.choices.length > 0 && (
                <p className="mt-1 text-xs text-[var(--vora-text-muted)]">
                    One of <span className="font-mono text-[var(--vora-text-secondary)]">{field.choices.join(', ')}</span>
                </p>
            )}
            {field.fields.length > 0 && (
                <>
                    <Button type="button" size="xs" className="mt-2" aria-expanded={isOpen} aria-controls={nestedId} onClick={() => setIsOpen(open => !open)}>
                        {isOpen ? `Hide what ${field.name} holds` : `Show what ${field.name} holds (${field.fields.length})`}
                    </Button>
                    <div id={nestedId} hidden={!isOpen} className="mt-1 border-l-2 border-[var(--vora-border-subtle)] pl-4">
                        {isOpen && <FieldList label={`What ${field.name} holds`} fields={field.fields} />}
                    </div>
                </>
            )}
        </li>
    );
}
