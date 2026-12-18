import { useMemo, useState } from 'react';
import type { LibrarySummary } from '../../../api/Media/libraryService';
import type { AccessTemplateVM } from '../../../api/Users/accessTemplateService';
import type { UserVM } from '../../../api/Users/userService';
import HealthBadge from '../Primitives/HealthBadge';
import {
    NO_FILTERS,
    featureLabels,
    filterAccounts,
    hasFilters,
    lastActiveLabel,
    signInOptions,
    type AccountFilters,
    type AccountSort,
    type RoleFilter,
    type StatusFilter,
} from './accountFilters';
import { libraryLine, templateOf } from './accessTemplates';
import { signInMethods } from './signInMethods';

interface AccountsTableProps {
    users: UserVM[];
    libraries: LibrarySummary[];
    templates: AccessTemplateVM[];
    hasLiveTv: boolean;
    currentAccountId: string | null;
    busy: boolean;
    initialFilters?: Partial<AccountFilters>;
    onOpen: (user: UserVM) => void;
    onTurnOff: (users: UserVM[]) => Promise<void>;
    onTurnOn: (users: UserVM[]) => Promise<void>;
    onDelete: (users: UserVM[]) => Promise<void>;
    onApplyTemplate: (template: AccessTemplateVM, users: UserVM[]) => Promise<void>;
}

const labelClass = 'block text-[10px] font-bold uppercase tracking-widest text-[var(--vora-text-muted)] mb-1';

export default function AccountsTable({ users, libraries, templates, hasLiveTv, currentAccountId, busy, initialFilters, onOpen, onTurnOff, onTurnOn, onDelete, onApplyTemplate }: AccountsTableProps) {
    const [filters, setFilters] = useState<AccountFilters>(() => ({ ...NO_FILTERS, ...initialFilters }));
    const [selected, setSelected] = useState<Set<string>>(new Set());

    const shown = useMemo(() => filterAccounts(users, filters), [users, filters]);
    const methods = useMemo(() => signInOptions(users), [users]);
    const selectable = shown.filter(u => u.id !== currentAccountId);
    const selectedUsers = users.filter(u => selected.has(u.id));
    const allShownSelected = selectable.length > 0 && selectable.every(u => selected.has(u.id));

    const update = (change: Partial<AccountFilters>) => setFilters(current => ({ ...current, ...change }));

    const toggle = (id: string) => setSelected(current => {
        const next = new Set(current);
        if (next.has(id)) next.delete(id); else next.add(id);
        return next;
    });

    const toggleAllShown = () => setSelected(current => {
        const next = new Set(current);
        if (allShownSelected) selectable.forEach(u => next.delete(u.id));
        else selectable.forEach(u => next.add(u.id));
        return next;
    });

    const runBulk = async (action: (targets: UserVM[]) => Promise<void>, targets: UserVM[]) => {
        await action(targets);
        setSelected(new Set());
    };

    const canTurnOff = selectedUsers.filter(u => !u.isDisabled);
    const canTurnOn = selectedUsers.filter(u => u.isDisabled);
    const canTakeTemplate = selectedUsers.filter(u => !u.isAdmin);

    const applyTemplate = async (templateId: string) => {
        const template = templates.find(t => t.id === templateId);
        if (template) await runBulk(targets => onApplyTemplate(template, targets), canTakeTemplate);
    };

    return (
        <section className="space-y-4" aria-label="Accounts">
            <div className="vora-card p-4 space-y-3">
                <div className="flex flex-wrap items-end gap-3">
                    <div className="flex-1 min-w-[14rem]">
                        <label htmlFor="account-search" className={labelClass}>Search</label>
                        <input
                            id="account-search"
                            type="search"
                            value={filters.search}
                            onChange={e => update({ search: e.target.value })}
                            placeholder="Name, email or profile"
                            className="vora-input w-full"
                        />
                    </div>
                    <div>
                        <label htmlFor="account-role" className={labelClass}>Role</label>
                        <select id="account-role" value={filters.role} onChange={e => update({ role: e.target.value as RoleFilter })} className="vora-input cursor-pointer">
                            <option value="all">Everyone</option>
                            <option value="admins">Admins</option>
                            <option value="members">Not admins</option>
                        </select>
                    </div>
                    <div>
                        <label htmlFor="account-status" className={labelClass}>Status</label>
                        <select id="account-status" value={filters.status} onChange={e => update({ status: e.target.value as StatusFilter })} className="vora-input cursor-pointer">
                            <option value="all">On and off</option>
                            <option value="on">On</option>
                            <option value="off">Turned off</option>
                        </select>
                    </div>
                    <div>
                        <label htmlFor="account-library" className={labelClass}>Can see</label>
                        <select id="account-library" value={filters.library} onChange={e => update({ library: e.target.value })} className="vora-input cursor-pointer max-w-[12rem]">
                            <option value="all">Any library</option>
                            {libraries.map(l => <option key={l.id} value={l.id}>{l.name}</option>)}
                        </select>
                    </div>
                    <div>
                        <label htmlFor="account-sign-in" className={labelClass}>Signs in with</label>
                        <select id="account-sign-in" value={filters.signIn} onChange={e => update({ signIn: e.target.value })} className="vora-input cursor-pointer">
                            <option value="all">Anything</option>
                            {methods.map(m => <option key={m} value={m}>{m}</option>)}
                            <option value="none">Not signed in yet</option>
                        </select>
                    </div>
                    {templates.length > 0 && (
                        <div>
                            <label htmlFor="account-template" className={labelClass}>Template</label>
                            <select id="account-template" value={filters.template} onChange={e => update({ template: e.target.value })} className="vora-input cursor-pointer max-w-[12rem]">
                                <option value="all">Any or none</option>
                                {templates.map(t => <option key={t.id} value={t.id}>{t.name}</option>)}
                                <option value="none">No template</option>
                            </select>
                        </div>
                    )}
                    <div>
                        <label htmlFor="account-sort" className={labelClass}>Sort by</label>
                        <select id="account-sort" value={filters.sort} onChange={e => update({ sort: e.target.value as AccountSort })} className="vora-input cursor-pointer">
                            <option value="name">Name</option>
                            <option value="lastActive">Last active</option>
                            <option value="email">Email</option>
                        </select>
                    </div>
                </div>
                <div className="flex flex-wrap items-center gap-3 text-xs text-[var(--vora-text-muted)]">
                    <span role="status">
                        {shown.length === users.length
                            ? `${users.length} account${users.length === 1 ? '' : 's'}`
                            : `${shown.length} of ${users.length} accounts`}
                    </span>
                    {hasFilters(filters) && (
                        <button type="button" onClick={() => setFilters({ ...NO_FILTERS, sort: filters.sort })} className="font-semibold text-[var(--vora-accent-text)] hover:underline cursor-pointer">
                            Clear filters
                        </button>
                    )}
                </div>
            </div>

            {selectedUsers.length > 0 && (
                <div className="vora-card px-4 py-3 flex flex-wrap items-center gap-3" role="region" aria-label="Selected accounts">
                    <span className="text-sm font-semibold text-[var(--vora-text-primary)]">{selectedUsers.length} selected</span>
                    <div className="flex flex-wrap gap-2 ml-auto">
                        {templates.length > 0 && (
                            <select
                                aria-label="Apply a template to the selected accounts"
                                value=""
                                disabled={busy || canTakeTemplate.length === 0}
                                title={canTakeTemplate.length === 0 ? 'Access templates leave admin accounts out' : undefined}
                                onChange={e => { void applyTemplate(e.target.value); }}
                                className="vora-input text-xs py-1.5 cursor-pointer disabled:opacity-50"
                            >
                                <option value="" disabled>Apply template…</option>
                                {templates.map(t => <option key={t.id} value={t.id}>{t.name}</option>)}
                            </select>
                        )}
                        <button type="button" disabled={busy || canTurnOff.length === 0} onClick={() => runBulk(onTurnOff, canTurnOff)} className="vora-button-secondary text-xs disabled:opacity-50">Turn off</button>
                        <button type="button" disabled={busy || canTurnOn.length === 0} onClick={() => runBulk(onTurnOn, canTurnOn)} className="vora-button-secondary text-xs disabled:opacity-50">Turn on</button>
                        <button type="button" disabled={busy} onClick={() => runBulk(onDelete, selectedUsers)} className="px-4 py-2 rounded-[var(--vora-radius-md)] text-xs font-semibold transition-colors cursor-pointer bg-[var(--vora-danger-soft)] text-[var(--vora-danger-text)] hover:bg-[var(--vora-danger-500)] hover:text-[var(--vora-bg-canvas)] focus-visible:bg-[var(--vora-danger-500)] focus-visible:text-[var(--vora-bg-canvas)] focus-visible:outline-none disabled:opacity-50 disabled:cursor-not-allowed">Delete</button>
                        <button type="button" disabled={busy} onClick={() => setSelected(new Set())} className="vora-button-secondary text-xs disabled:opacity-50">Clear selection</button>
                    </div>
                </div>
            )}

            <div className="vora-card p-0 overflow-hidden">
                <div className="overflow-x-auto">
                    <table className="w-full text-sm max-md:min-w-[48rem]">
                        <thead>
                            <tr className="text-[10px] font-bold uppercase tracking-wider text-[var(--vora-text-muted)] border-b border-[var(--vora-border-subtle)]">
                                <th className="w-10 py-3 pl-4">
                                    <input
                                        type="checkbox"
                                        aria-label="Select every account shown"
                                        checked={allShownSelected}
                                        disabled={selectable.length === 0}
                                        onChange={toggleAllShown}
                                        className="cursor-pointer"
                                    />
                                </th>
                                <th className="text-left py-3 pr-3">Account</th>
                                <th className="text-left py-3 pr-3">Access</th>
                                <th className="text-left py-3 pr-3">Features</th>
                                <th className="text-left py-3 pr-3">Profiles</th>
                                <th className="text-left py-3 pr-3">Signs in with</th>
                                <th className="text-left py-3 pr-4">Last active</th>
                            </tr>
                        </thead>
                        <tbody>
                            {shown.length === 0 ? (
                                <tr>
                                    <td colSpan={7} className="py-10 text-center text-sm text-[var(--vora-text-muted)]">No accounts match.</td>
                                </tr>
                            ) : shown.map(user => {
                                const libs = libraryLine(user, libraries);
                                const template = templateOf(user, templates);
                                const features = featureLabels(user, hasLiveTv);
                                const userMethods = signInMethods(user);
                                const isSelf = user.id === currentAccountId;
                                return (
                                    <tr
                                        key={user.id}
                                        onClick={() => onOpen(user)}
                                        className={`border-b border-[var(--vora-border-subtle)] last:border-b-0 cursor-pointer hover:bg-[var(--vora-bg-sunken)]/50 transition-colors ${user.isDisabled ? 'opacity-60' : ''}`}
                                    >
                                        <td className="py-3 pl-4 align-middle" onClick={e => e.stopPropagation()}>
                                            <input
                                                type="checkbox"
                                                aria-label={`Select ${user.displayName}`}
                                                checked={selected.has(user.id)}
                                                disabled={isSelf}
                                                title={isSelf ? "Your own account can't be turned off or deleted here" : undefined}
                                                onChange={() => toggle(user.id)}
                                                className="cursor-pointer disabled:cursor-not-allowed"
                                            />
                                        </td>
                                        <td className="py-3 pr-3">
                                            <div className="flex items-center gap-3 min-w-0">
                                                <div className="w-8 h-8 rounded-full bg-[var(--vora-bg-sunken)] text-[var(--vora-text-secondary)] flex items-center justify-center font-bold text-xs shrink-0" aria-hidden="true">
                                                    {user.displayName.charAt(0).toUpperCase()}
                                                </div>
                                                <div className="min-w-0">
                                                    <div className="flex items-center gap-2">
                                                        <button
                                                            type="button"
                                                            onClick={e => { e.stopPropagation(); onOpen(user); }}
                                                            className="font-semibold text-[var(--vora-text-primary)] truncate hover:underline cursor-pointer text-left"
                                                        >
                                                            {user.displayName}
                                                        </button>
                                                        {user.isAdmin && <HealthBadge tone="warn" showDot={false}>Admin</HealthBadge>}
                                                        {user.isDisabled && <HealthBadge tone="error" showDot={false}>Off</HealthBadge>}
                                                        {isSelf && <HealthBadge tone="neutral" showDot={false}>You</HealthBadge>}
                                                    </div>
                                                    <p className="text-xs text-[var(--vora-text-muted)] truncate">{user.email}</p>
                                                </div>
                                            </div>
                                        </td>
                                        <td className="py-3 pr-3 whitespace-nowrap">
                                            {templates.length > 0 && (
                                                <p className={`text-xs font-semibold ${template ? 'text-[var(--vora-text-primary)]' : 'text-[var(--vora-text-muted)]'}`}>
                                                    {user.isAdmin ? 'Full access' : template ? template.name : 'Own access'}
                                                </p>
                                            )}
                                            <p className="text-[var(--vora-text-secondary)]" title={libs.title}>{libs.text}</p>
                                        </td>
                                        <td className="py-3 pr-3">
                                            {features.length === 0 ? (
                                                <span className="text-xs text-[var(--vora-text-muted)]">None</span>
                                            ) : (
                                                <div className="flex flex-wrap gap-1">
                                                    {features.map(f => (
                                                        <span key={f} className="text-[10px] font-semibold px-1.5 py-0.5 rounded bg-[var(--vora-bg-sunken)] text-[var(--vora-text-secondary)] whitespace-nowrap">{f}</span>
                                                    ))}
                                                </div>
                                            )}
                                        </td>
                                        <td className="py-3 pr-3 text-[var(--vora-text-secondary)]" title={user.profiles.map(p => p.name).join(', ')}>
                                            {user.profiles.length}
                                        </td>
                                        <td className="py-3 pr-3 text-xs text-[var(--vora-text-secondary)]">
                                            {userMethods.length > 0 ? userMethods.join(' · ') : <span className="text-[var(--vora-text-muted)]">Not yet</span>}
                                        </td>
                                        <td className="py-3 pr-4 text-xs text-[var(--vora-text-secondary)] whitespace-nowrap" title={user.lastActiveAt ? new Date(user.lastActiveAt).toLocaleString() : undefined}>
                                            {lastActiveLabel(user.lastActiveAt)}
                                        </td>
                                    </tr>
                                );
                            })}
                        </tbody>
                    </table>
                </div>
            </div>
        </section>
    );
}
