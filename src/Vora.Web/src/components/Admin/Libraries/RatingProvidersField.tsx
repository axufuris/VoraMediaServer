import type { PluginOptionVM } from '../../../api/System/pluginAdminService';
import { ratingProviderFields, ratingProviderList, type RatingProviderFields } from './ratingProviderList';

interface Props {
    value: RatingProviderFields;
    providers: PluginOptionVM[];
    onChange: (next: Required<RatingProviderFields>) => void;
}

export default function RatingProvidersField({ value, providers, onChange }: Props) {
    const list = ratingProviderList(value);
    const unused = providers.filter(provider => !list.includes(provider.id));
    const nameOf = (id: string) => providers.find(provider => provider.id === id)?.name ?? id;

    const update = (next: string[]) => onChange(ratingProviderFields(next));
    const replace = (index: number, id: string) => update(list.map((current, i) => (i === index ? id : current)));
    const remove = (index: number) => update(list.filter((_, i) => i !== index));
    const move = (index: number, by: number) => {
        const next = [...list];
        [next[index], next[index + by]] = [next[index + by], next[index]];
        update(next);
    };

    return (
        <div>
            <span id="rating-providers-label" className="block text-xs font-bold uppercase tracking-widest text-[var(--vora-text-muted)] mb-1.5">Third Party Ratings</span>
            <ol aria-labelledby="rating-providers-label" className="space-y-2">
                {list.map((id, index) => (
                    <li key={`${id}-${index}`} className="flex items-center gap-2">
                        <span className="w-6 shrink-0 text-center text-xs font-bold text-[var(--vora-text-muted)]">{index + 1}</span>
                        <select
                            aria-label={`Rating ${index + 1}`}
                            value={id}
                            onChange={e => replace(index, e.target.value)}
                            className="vora-input cursor-pointer flex-1 min-w-0"
                        >
                            <option value={id}>{nameOf(id)}</option>
                            {unused.map(provider => <option key={provider.id} value={provider.id}>{provider.name}</option>)}
                        </select>
                        <button type="button" aria-label={`Move rating ${index + 1} up`} disabled={index === 0} onClick={() => move(index, -1)} className="vora-button-secondary text-xs disabled:opacity-40">↑</button>
                        <button type="button" aria-label={`Move rating ${index + 1} down`} disabled={index === list.length - 1} onClick={() => move(index, 1)} className="vora-button-secondary text-xs disabled:opacity-40">↓</button>
                        <button type="button" aria-label={`Remove rating ${index + 1}`} onClick={() => remove(index)} className="vora-button-secondary text-xs">Remove</button>
                    </li>
                ))}
            </ol>
            {list.length === 0 && <p className="text-sm text-[var(--vora-text-secondary)]">No third-party ratings.</p>}
            <button
                type="button"
                onClick={() => update([...list, unused[0].id])}
                disabled={unused.length === 0}
                className="vora-button-secondary text-xs mt-2 disabled:opacity-40"
            >
                Add rating
            </button>
            <p className="text-xs text-[var(--vora-text-muted)] mt-1.5">
                Every rating shows on a title's page and poster overlay, in this order. The first is the main rating: smart playlists and the rows ranked by rating use it.
            </p>
        </div>
    );
}
