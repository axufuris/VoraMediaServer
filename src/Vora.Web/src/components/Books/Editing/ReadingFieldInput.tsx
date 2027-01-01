import { ratingChoices } from '../../../utils/contentRatings';
import { SelectField, TextArea, TextField } from '../../Client/Primitives/Field';
import type { ReadingField } from './readingFields';

interface ReadingFieldInputProps {
    id: string;
    label?: string;
    field: ReadingField;
    value: string;
    onChange: (value: string) => void;
}

export default function ReadingFieldInput({ id, label, field, value, onChange }: ReadingFieldInputProps) {
    if (field.shape === 'text' || field.shape === 'list') {
        return <TextArea id={id} aria-label={label} rows={field.shape === 'text' ? 6 : Math.max(2, value.split('\n').length)} value={value} onChange={event => onChange(event.target.value)} className="w-full resize-y" />;
    }
    if (field.shape === 'rating') {
        return (
            <SelectField id={id} aria-label={label} value={value} onChange={event => onChange(event.target.value)} className="w-full">
                <option value="">Not rated</option>
                {ratingChoices('book', value).map(rating => <option key={rating} value={rating}>{rating}</option>)}
            </SelectField>
        );
    }
    if (field.shape === 'direction') {
        return (
            <SelectField id={id} aria-label={label} value={value} onChange={event => onChange(event.target.value)} className="w-full">
                <option value="">Not set</option>
                <option value="LeftToRight">Left to right</option>
                <option value="RightToLeft">Right to left</option>
            </SelectField>
        );
    }
    return (
        <TextField
            id={id}
            aria-label={label}
            type={field.shape === 'line' ? 'text' : field.shape}
            step={field.shape === 'number' ? 'any' : undefined}
            min={field.shape === 'number' ? 0 : undefined}
            value={value}
            onChange={event => onChange(event.target.value)}
            className={`w-full ${field.shape === 'date' ? 'color-scheme-dark' : ''}`}
        />
    );
}
