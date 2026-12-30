import { completeCustomTemplate, findBuiltInTemplate } from '../../../theme/builtInClientTemplates';
import type { ThemeManifest } from '../../../theme/types';
import type { AdminTemplateVM, TemplateMetaVM } from '../../../api/System/clientTemplateService';
import HealthBadge from '../Primitives/HealthBadge';
import { sharingSummary } from './templateSharing';

interface TemplateSwatch {
    canvas: string;
    surface: string;
    raised: string;
    accent: string;
    accentText: string;
    text: string;
    textMuted: string;
    border: string;
}

const swatchOf = ({ tokens: { colors } }: ThemeManifest): TemplateSwatch => ({
    canvas: colors.bgCanvas,
    surface: colors.bgSurface,
    raised: colors.bgRaised,
    accent: colors.accent500,
    accentText: colors.accentText,
    text: colors.textPrimary,
    textMuted: colors.textMuted,
    border: colors.borderSubtle,
});

const PLACEHOLDER_SWATCH: TemplateSwatch = {
    canvas: 'var(--vora-bg-sunken)',
    surface: 'var(--vora-bg-surface)',
    raised: 'var(--vora-bg-raised)',
    accent: 'var(--vora-border-strong)',
    accentText: 'var(--vora-text-disabled)',
    text: 'var(--vora-text-muted)',
    textMuted: 'var(--vora-text-disabled)',
    border: 'var(--vora-border-subtle)',
};

function TemplatePreview({ template, colors }: { template: TemplateMetaVM; colors: ThemeManifest | undefined }) {
    if (template.preview) {
        return (
            <div className="h-32 overflow-hidden" style={{ borderBottom: '1px solid var(--vora-border-subtle)' }}>
                <img src={template.preview} alt={`${template.name} preview`} className="h-full w-full object-cover" />
            </div>
        );
    }

    const s = colors ? swatchOf(colors) : PLACEHOLDER_SWATCH;
    return (
        <div
            className="relative h-32 overflow-hidden"
            style={{ background: s.canvas, borderBottom: '1px solid var(--vora-border-subtle)' }}
            aria-label={`${template.name} preview`}
        >
            <div style={{ position: 'absolute', left: 0, top: 0, bottom: 0, width: 26, background: s.surface, borderRight: `1px solid ${s.border}` }} />
            <div style={{ position: 'absolute', left: 5, top: 8, height: 5, width: 16, borderRadius: 1.5, background: s.accent }} />
            <div style={{ position: 'absolute', left: 5, top: 18, height: 3, width: 12, borderRadius: 1, background: s.textMuted, opacity: 0.55 }} />
            <div style={{ position: 'absolute', left: 5, top: 26, height: 3, width: 14, borderRadius: 1, background: s.textMuted, opacity: 0.55 }} />
            <div style={{ position: 'absolute', left: 5, top: 34, height: 3, width: 10, borderRadius: 1, background: s.textMuted, opacity: 0.4 }} />

            <div style={{ position: 'absolute', left: 36, top: 10, height: 5, width: 70, borderRadius: 1.5, background: s.text, opacity: 0.95 }} />
            <div style={{ position: 'absolute', left: 36, top: 20, height: 3, width: 110, borderRadius: 1, background: s.textMuted, opacity: 0.6 }} />

            <div
                style={{
                    position: 'absolute',
                    left: 36,
                    right: 12,
                    top: 32,
                    height: 76,
                    borderRadius: 6,
                    background: s.surface,
                    border: `1px solid ${s.border}`,
                    overflow: 'hidden',
                }}
            >
                <div style={{ position: 'absolute', inset: 0, background: `linear-gradient(120deg, ${s.raised} 0%, ${s.surface} 100%)` }} />
                <div style={{ position: 'absolute', left: 8, top: 10, height: 4, width: 50, borderRadius: 1, background: s.text, opacity: 0.9 }} />
                <div style={{ position: 'absolute', left: 8, top: 18, height: 3, width: 36, borderRadius: 1, background: s.textMuted, opacity: 0.6 }} />

                <div
                    style={{
                        position: 'absolute',
                        left: 8,
                        bottom: 8,
                        height: 18,
                        width: 44,
                        borderRadius: 4,
                        background: s.accent,
                        display: 'flex',
                        alignItems: 'center',
                        paddingLeft: 8,
                    }}
                >
                    <div style={{ width: 0, height: 0, borderLeft: `6px solid ${s.text}`, borderTop: '4px solid transparent', borderBottom: '4px solid transparent' }} />
                    <div style={{ marginLeft: 6, height: 3, width: 20, borderRadius: 1, background: s.text, opacity: 0.9 }} />
                </div>
                <div
                    style={{
                        position: 'absolute',
                        left: 58,
                        bottom: 8,
                        height: 18,
                        width: 44,
                        borderRadius: 4,
                        border: `1px solid ${s.border}`,
                        background: 'transparent',
                    }}
                />

                <div style={{ position: 'absolute', right: 10, top: 10, height: 26, width: 22, borderRadius: 3, background: s.raised, border: `1px solid ${s.border}` }} />
            </div>
        </div>
    );
}

export interface TemplateCardActions {
    onSetDefault: () => void;
    onEdit: () => void;
    onCopy: () => void;
    onShare: () => void;
    onExport: () => void;
    onDelete: () => void;
}

export default function TemplateCard({ item, isDefault, isBusy, ...actions }: { item: AdminTemplateVM; isDefault: boolean; isBusy: boolean } & TemplateCardActions) {
    const { template, canEdit, sharing, warnings, manifest } = item;
    const colors = manifest ? completeCustomTemplate(manifest, '') : findBuiltInTemplate(template.id);
    const action = (label: string, onClick: () => void, danger = false) => (
        <button
            type="button"
            onClick={onClick}
            disabled={isBusy}
            aria-label={`${label} ${template.name}`}
            className="vora-button-secondary cursor-pointer text-xs disabled:opacity-50"
            style={danger ? { color: 'var(--vora-danger-text)' } : undefined}
        >
            {label}
        </button>
    );

    return (
        <div className="vora-card flex flex-col overflow-hidden" style={isDefault ? { boxShadow: '0 0 0 2px var(--vora-accent-500)' } : undefined}>
            <TemplatePreview template={template} colors={colors} />
            <div className="flex flex-1 flex-col p-5">
                <div className="mb-1 flex items-start justify-between gap-2">
                    <h3 className="m-0 min-w-0 text-sm font-semibold [overflow-wrap:anywhere]" style={{ color: 'var(--vora-text-primary)' }}>{template.name}</h3>
                    <div className="flex shrink-0 gap-1.5">
                        <HealthBadge tone={template.isBuiltIn ? 'neutral' : 'info'} showDot={false}>{template.isBuiltIn ? 'Built-in' : 'Custom'}</HealthBadge>
                        {isDefault && <HealthBadge tone="ok">Default</HealthBadge>}
                    </div>
                </div>
                {template.description && <p className="m-0 text-xs" style={{ color: 'var(--vora-text-muted)' }}>{template.description}</p>}
                {!template.isBuiltIn && (
                    <p className="m-0 mt-2 text-xs" style={{ color: 'var(--vora-text-secondary)' }}>
                        {sharingSummary(sharing)}
                        {isDefault && !sharing.everyone && ' Everyone else gets Vora Cinema. Share it with everyone, or set another default.'}
                    </p>
                )}
                {warnings.length > 0 && (
                    <ul className="m-0 mt-2 list-none space-y-1 p-0 text-xs" style={{ color: 'var(--vora-warning-text)' }}>
                        {warnings.map(warning => <li key={warning}>{warning}</li>)}
                    </ul>
                )}
                <div className="mt-auto pt-4">
                    <div className="flex flex-wrap items-center gap-2 border-t pt-3" style={{ borderColor: 'var(--vora-border-subtle)' }}>
                        {canEdit && action('Edit', actions.onEdit)}
                        {action('Copy', actions.onCopy)}
                        {!template.isBuiltIn && action('Share', actions.onShare)}
                        {!template.isBuiltIn && action('Export', actions.onExport)}
                        {canEdit && action('Delete', actions.onDelete, true)}
                        {isDefault
                            ? <span className="ml-auto text-xs font-semibold" style={{ color: 'var(--vora-text-muted)' }}>Server default</span>
                            : (
                                <button
                                    type="button"
                                    onClick={actions.onSetDefault}
                                    disabled={isBusy}
                                    aria-label={`Set ${template.name} as default`}
                                    className="vora-button-primary ml-auto cursor-pointer text-xs disabled:opacity-50"
                                >
                                    Set as default
                                </button>
                            )}
                    </div>
                </div>
            </div>
        </div>
    );
}
