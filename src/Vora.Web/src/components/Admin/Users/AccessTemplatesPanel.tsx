import type { LibrarySummary } from '../../../api/Media/libraryService';
import type { AccessTemplateVM } from '../../../api/Users/accessTemplateService';
import HealthBadge from '../Primitives/HealthBadge';
import { featureLabels } from './accountFilters';
import { libraryLine, newAccountsLine } from './accessTemplates';

interface AccessTemplatesPanelProps {
    templates: AccessTemplateVM[];
    libraries: LibrarySummary[];
    hasLiveTv: boolean;
    busy: boolean;
    onNew: () => void;
    onEdit: (template: AccessTemplateVM) => void;
    onMakeDefault: (template: AccessTemplateVM) => Promise<void>;
    onDelete: (template: AccessTemplateVM) => Promise<void>;
    onShowAccounts: (template: AccessTemplateVM) => void;
}

// Named sets of access, so twenty people don't each need their access set by hand: new
// accounts take the default one, and an admin applies one to many accounts at once from
// the accounts table. A change to a template reaches every account on it.
export default function AccessTemplatesPanel({ templates, libraries, hasLiveTv, busy, onNew, onEdit, onMakeDefault, onDelete, onShowAccounts }: AccessTemplatesPanelProps) {
    return (
        <section className="space-y-4" aria-labelledby="templates-heading">
            <div className="vora-card p-5 flex flex-wrap items-start justify-between gap-4">
                <div className="max-w-2xl">
                    <h2 id="templates-heading" className="text-base font-semibold text-[var(--vora-text-primary)]">Access templates</h2>
                    <p className="text-sm text-[var(--vora-text-muted)] mt-0.5">
                        Set up what a kind of account can reach once, then give it to people: new accounts take the default template, and you can apply any template to accounts from the Accounts tab. Changing a template changes every account on it.
                    </p>
                    <p className="text-sm text-[var(--vora-text-secondary)] mt-2">{newAccountsLine(templates)}</p>
                </div>
                <button type="button" onClick={onNew} disabled={busy} className="vora-button-primary disabled:opacity-50">New template</button>
            </div>

            {templates.length === 0 ? (
                <div className="vora-card p-8 text-center space-y-2">
                    <p className="text-sm font-semibold text-[var(--vora-text-primary)]">No templates yet</p>
                    <p className="text-sm text-[var(--vora-text-muted)] max-w-lg mx-auto">
                        Try one for your family with every library and requests, and one for friends with just the movies. Make one the default and everyone who joins gets it.
                    </p>
                </div>
            ) : (
                <ul className="space-y-3">
                    {templates.map(template => {
                        const libs = libraryLine(template, libraries);
                        const features = featureLabels(template, hasLiveTv);
                        return (
                            <li key={template.id} className="vora-card p-4 flex flex-wrap items-start gap-4 max-md:flex-col max-md:gap-3" aria-label={template.name}>
                                <div className="min-w-0 flex-1 space-y-1.5 max-md:self-stretch">
                                    <div className="flex items-center gap-2 flex-wrap">
                                        <h3 className="text-sm font-semibold text-[var(--vora-text-primary)]">{template.name}</h3>
                                        {template.isDefault && <HealthBadge tone="info" showDot={false}>Default for new accounts</HealthBadge>}
                                    </div>
                                    {template.description && <p className="text-sm text-[var(--vora-text-secondary)]">{template.description}</p>}
                                    <div className="flex flex-wrap items-center gap-1.5 text-xs text-[var(--vora-text-secondary)]">
                                        <span title={libs.title}>{libs.text}</span>
                                        {features.map(f => (
                                            <span key={f} className="text-[10px] font-semibold px-1.5 py-0.5 rounded bg-[var(--vora-bg-sunken)] text-[var(--vora-text-secondary)] whitespace-nowrap">{f}</span>
                                        ))}
                                    </div>
                                    <button
                                        type="button"
                                        onClick={() => onShowAccounts(template)}
                                        disabled={template.accountCount === 0}
                                        className="text-xs font-semibold text-[var(--vora-accent-text)] hover:underline cursor-pointer disabled:text-[var(--vora-text-muted)] disabled:no-underline disabled:cursor-default"
                                    >
                                        {template.accountCount === 0 ? 'No accounts on it' : template.accountCount === 1 ? '1 account' : `${template.accountCount} accounts`}
                                    </button>
                                </div>
                                <div className="flex flex-wrap gap-2">
                                    <button type="button" onClick={() => onEdit(template)} disabled={busy} className="vora-button-secondary text-xs disabled:opacity-50">Edit</button>
                                    {!template.isDefault && (
                                        <button type="button" onClick={() => { void onMakeDefault(template); }} disabled={busy} className="vora-button-secondary text-xs disabled:opacity-50">Make default</button>
                                    )}
                                    <button
                                        type="button"
                                        onClick={() => { void onDelete(template); }}
                                        disabled={busy}
                                        className="px-4 py-2 rounded-[var(--vora-radius-md)] text-xs font-semibold transition-colors cursor-pointer bg-[var(--vora-danger-soft)] text-[var(--vora-danger-text)] hover:bg-[var(--vora-danger-500)] hover:text-[var(--vora-bg-canvas)] focus-visible:bg-[var(--vora-danger-500)] focus-visible:text-[var(--vora-bg-canvas)] focus-visible:outline-none disabled:opacity-50 disabled:cursor-not-allowed"
                                    >
                                        Delete
                                    </button>
                                </div>
                            </li>
                        );
                    })}
                </ul>
            )}
        </section>
    );
}
