import { useState } from 'react';
import { SelectField, TextField } from '../../Client/Primitives/Field';

const OTHER = '__other__';

interface ModelPickerProps {
    id: string;
    value: string;
    onChange: (value: string) => void;
    // The models the server says it has. With none, the name is typed.
    options: string[];
    // What an empty value means, offered as the first choice. Leave out when
    // a model has to be chosen.
    emptyLabel?: string;
    placeholder?: string;
}

// A list of the server's models with a way out of it: a model the list does not
// show, or a server that could not be asked, still takes a typed name.
export default function ModelPicker({ id, value, onChange, options, emptyLabel, placeholder }: ModelPickerProps) {
    const [typing, setTyping] = useState(false);
    const listed = value === '' || options.includes(value);
    const typed = typing || !listed;

    if (options.length === 0) {
        return (
            <TextField
                id={id}
                type="text"
                value={value}
                onChange={e => onChange(e.target.value)}
                placeholder={placeholder ?? emptyLabel}
                className="font-mono"
                autoComplete="off"
                spellCheck={false}
            />
        );
    }

    return (
        <div className="flex flex-col gap-2">
            <SelectField
                id={id}
                value={typed ? OTHER : value}
                onChange={e => {
                    if (e.target.value === OTHER) {
                        setTyping(true);
                        return;
                    }
                    setTyping(false);
                    onChange(e.target.value);
                }}
            >
                {emptyLabel !== undefined
                    ? <option value="">{emptyLabel}</option>
                    : value === '' && <option value="">Choose a model…</option>}
                {options.map(option => <option key={option} value={option}>{option}</option>)}
                <option value={OTHER}>Another model…</option>
            </SelectField>
            {typed && (
                <TextField
                    type="text"
                    aria-label="Model name"
                    value={value}
                    onChange={e => onChange(e.target.value)}
                    placeholder={placeholder ?? 'Model name'}
                    className="font-mono"
                    autoComplete="off"
                    spellCheck={false}
                />
            )}
        </div>
    );
}
