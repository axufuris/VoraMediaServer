import { AGE_RATINGS } from '../../../utils/bookProgress';
import { SelectField } from '../../Client/Primitives/Field';
import FieldLabel from '../Primitives/FieldLabel';
import { LIBRARY_INFO } from './libraryFieldInfo';

interface DefaultAgeRatingFieldProps {
    value: string | null | undefined;
    onChange: (rating: string | null) => void;
}

export default function DefaultAgeRatingField({ value, onChange }: DefaultAgeRatingFieldProps) {
    return (
        <div>
            <FieldLabel info={LIBRARY_INFO.defaultAgeRating}>Default Age Rating</FieldLabel>
            <SelectField aria-label="Default Age Rating" value={value ?? ''} onChange={event => onChange(event.target.value || null)}>
                <option value="">None (unrated)</option>
                {AGE_RATINGS.map(rating => <option key={rating} value={rating}>{rating}</option>)}
            </SelectField>
        </div>
    );
}
