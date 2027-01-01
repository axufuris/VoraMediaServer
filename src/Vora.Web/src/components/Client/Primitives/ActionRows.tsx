import type { MenuEntry } from './menuEntries';
import MenuItem from './MenuItem';

export default function ActionRows({ entries, onDone }: { entries: MenuEntry[]; onDone: () => void }) {
    return entries.map(entry => entry.kind === 'action' && (
        <MenuItem key={entry.key} onClick={() => { entry.onSelect(); onDone(); }}>{entry.label}</MenuItem>
    ));
}
