import { Link } from 'react-router-dom';
import type { ApiScope } from '../../../../api/Integrations/integrationsService';
import { SelectField, TextField } from '../../../Client/Primitives/Field';
import { shortPath, type ApiGroup } from './apiCalls';
import MethodBadge from './MethodBadge';

interface CallListProps {
    groups: ApiGroup[];
    scopes: ApiScope[];
    selected: string;
    startId: string;
    search: string;
    scope: string;
    onSearch: (text: string) => void;
    onScope: (scope: string) => void;
}

const ROW = 'vora-row-interactive vora-focus-fill block px-4 py-2.5';
const FOCUSED_BADGE = 'focus-visible:[--vora-info-text:var(--vora-accent-contrast)] focus-visible:[--vora-success-text:var(--vora-accent-contrast)] focus-visible:[--vora-danger-text:var(--vora-accent-contrast)]';
const OPEN = 'bg-[var(--vora-accent-soft)]';

export default function CallList({ groups, scopes, selected, startId, search, scope, onSearch, onScope }: CallListProps) {
    const count = groups.reduce((total, group) => total + group.calls.length, 0);
    const link = (id: string) => ({ to: { search: `?call=${encodeURIComponent(id)}` }, 'aria-current': selected === id ? 'page' as const : undefined });

    return (
        <nav aria-label="API calls" className="vora-card flex max-h-[inherit] flex-col overflow-hidden p-0">
            <div className="space-y-2 border-b border-[var(--vora-border-subtle)] p-4">
                <TextField type="search" aria-label="Search the API" placeholder="Search, such as watched or scan" value={search} onChange={e => onSearch(e.target.value)} className="w-full" />
                <SelectField aria-label="Permission" value={scope} onChange={e => onScope(e.target.value)} className="w-full">
                    <option value="">Every permission</option>
                    {scopes.map(item => <option key={item.id} value={item.id}>{item.name}</option>)}
                </SelectField>
                <p role="status" className="text-xs text-[var(--vora-text-muted)]">{count === 1 ? '1 call' : `${count} calls`}</p>
            </div>
            <div className="min-h-0 flex-1 overflow-y-auto pb-2">
                <Link {...link(startId)} className={`${ROW} text-sm font-semibold text-[var(--vora-text-primary)] ${selected === startId ? OPEN : ''}`}>Getting started</Link>
                {count === 0 && <p className="px-4 py-6 text-sm text-[var(--vora-text-muted)]">Nothing matches. Try another word or permission.</p>}
                {groups.map(group => (
                    <section key={group.name} aria-label={group.name}>
                        <h2 className="px-4 pb-1 pt-4 text-[11px] font-bold uppercase tracking-wider text-[var(--vora-text-muted)]">{group.name}</h2>
                        <ul>
                            {group.calls.map(call => (
                                <li key={call.id}>
                                    <Link {...link(call.id)} className={`${ROW} ${FOCUSED_BADGE} ${selected === call.id ? OPEN : ''}`}>
                                        <span className="block text-sm font-medium text-[var(--vora-text-primary)]">{call.summary}</span>
                                        <span className="mt-1 flex items-center gap-2">
                                            <MethodBadge method={call.method} />
                                            <span className="min-w-0 truncate font-mono text-xs text-[var(--vora-text-muted)]">{shortPath(call.path)}</span>
                                        </span>
                                    </Link>
                                </li>
                            ))}
                        </ul>
                    </section>
                ))}
            </div>
        </nav>
    );
}
