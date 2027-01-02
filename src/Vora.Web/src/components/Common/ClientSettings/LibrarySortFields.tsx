import { SORT_KEYS, SORT_LABELS } from '../../../utils/librarySort';
import { ServerDefault, type SortForm } from './clientSettingsForm';
import { SelectField } from '../../Client/Primitives/Field';

const labelClass = 'mb-1.5 block text-xs font-semibold uppercase tracking-wider';

const pickedSort = (value: string): SortForm['sortBy'] =>
    SORT_KEYS.find(key => key === value) ?? ServerDefault;

interface LibrarySortFieldsProps {
    form: SortForm;
    onChange: (patch: Partial<SortForm>) => void;
}

export default function LibrarySortFields({ form, onChange }: LibrarySortFieldsProps) {
    const usesServerDefault = form.sortBy === ServerDefault;

    return (
        <div className="grid grid-cols-1 gap-5 md:grid-cols-2">
            <div>
                <label htmlFor="library-sort-by" className={labelClass} style={{ color: 'var(--vora-text-muted)' }}>Sort by</label>
                <SelectField id="library-sort-by" value={form.sortBy} onChange={e => onChange({ sortBy: pickedSort(e.target.value) })} className="w-full">
                    <option value={ServerDefault}>Server default (titles A to Z, Other Videos newest first)</option>
                    {SORT_KEYS.map(key => <option key={key} value={key}>{SORT_LABELS[key]}</option>)}
                </SelectField>
            </div>
            <div>
                <label htmlFor="library-sort-order" className={labelClass} style={{ color: 'var(--vora-text-muted)' }}>Order</label>
                <SelectField
                    id="library-sort-order"
                    value={!usesServerDefault && form.descending ? 'desc' : 'asc'}
                    onChange={e => onChange({ descending: e.target.value === 'desc' })}
                    disabled={usesServerDefault}
                    className="w-full"
                >
                    <option value="asc">Ascending</option>
                    <option value="desc">Descending</option>
                </SelectField>
            </div>
        </div>
    );
}
