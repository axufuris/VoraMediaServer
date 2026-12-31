import type { ReactNode } from 'react';
import type { ThemeManifest } from '../../../theme/types';
import type { TemplateMetaVM } from '../../../api/System/clientTemplateService';
import HealthBadge from '../Primitives/HealthBadge';
import Button from '../../Client/Primitives/Button';

export interface ManifestCardAction {
    label: string;
    onClick: () => void;
    isDanger?: boolean;
}

interface ManifestCardProps {
    template: TemplateMetaVM;
    /** What the small drawing is colored with when there is no preview picture. */
    colors: ThemeManifest | undefined;
    /** The small drawing shows a page to watch from, or one of the admin's lists. */
    drawing?: 'client' | 'admin';
    warnings: string[];
    note?: ReactNode;
    actions: ManifestCardAction[];
    isDefault: boolean;
    defaultLabel: string;
    isBusy: boolean;
    onSetDefault: () => void;
}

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

const ROW_WIDTHS = [58, 74, 46];

function AdminDrawing({ colors }: { colors: ThemeManifest }) {
    const s = swatchOf(colors);
    const { sidebar, topBar } = colors.style ?? {};
    const menuText = sidebar?.text ?? s.textMuted;
    return (
        <div className="flex h-full flex-col" style={{ background: s.canvas }}>
            <div className="flex h-3.5 shrink-0 items-center px-2" style={{ background: topBar?.fill ?? s.surface, borderBottom: `1px solid ${topBar?.border ?? s.border}` }}>
                <div style={{ height: 3, width: 26, background: topBar?.text ?? s.text }} />
            </div>
            <div className="flex min-h-0 flex-1">
                <div className="flex w-12 shrink-0 flex-col gap-1.5 p-1.5" style={{ background: sidebar?.fill ?? s.surface, borderRight: `1px solid ${sidebar?.border ?? s.border}` }}>
                    <div className="flex h-3 items-center px-1" style={{ background: sidebar?.openFill ?? colors.tokens.colors.accentSoft, borderRadius: 2 }}>
                        <div style={{ height: 3, width: 20, background: sidebar?.openText ?? s.accentText }} />
                    </div>
                    {[24, 18, 28, 20].map(width => <div key={width} className="ml-1" style={{ height: 3, width, background: menuText, opacity: 0.7 }} />)}
                </div>
                <div className="min-w-0 flex-1 p-3">
                    <div className="flex items-center justify-between">
                        <div style={{ height: 5, width: 60, background: s.text }} />
                        <div style={{ height: 11, width: 30, borderRadius: 3, background: s.accent }} />
                    </div>
                    <div className="mt-2.5" style={{ background: s.surface, border: `1px solid ${colors.style?.cards?.border ?? s.border}`, borderRadius: 5 }}>
                        {ROW_WIDTHS.map((width, index) => (
                            <div key={width} className="flex items-center justify-between px-2.5 py-2" style={index > 0 ? { borderTop: `1px solid ${s.border}` } : undefined}>
                                <div style={{ height: 3, width, background: s.text, opacity: 0.85 }} />
                                <div style={{ height: 5, width: 16, borderRadius: 3, background: index === 1 ? s.border : s.accent }} />
                            </div>
                        ))}
                    </div>
                </div>
            </div>
        </div>
    );
}

export function TemplatePreview({ template, colors, drawing }: Pick<ManifestCardProps, 'template' | 'colors' | 'drawing'>) {
    if (template.preview) {
        return (
            <div className="h-32 overflow-hidden" style={{ borderBottom: '1px solid var(--vora-border-subtle)' }}>
                <img src={template.preview} alt={`${template.name} preview`} className="h-full w-full object-cover" />
            </div>
        );
    }

    if (drawing === 'admin' && colors) {
        return (
            <div className="h-32 overflow-hidden" style={{ borderBottom: '1px solid var(--vora-border-subtle)' }} role="img" aria-label={`${template.name} preview`}>
                <AdminDrawing colors={colors} />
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

/** One client template or admin theme in its list. */
export default function ManifestCard({ template, colors, drawing = 'client', warnings, note, actions, isDefault, defaultLabel, isBusy, onSetDefault }: ManifestCardProps) {
    return (
        <div className="vora-card flex flex-col overflow-hidden" style={isDefault ? { boxShadow: '0 0 0 2px var(--vora-accent-500)' } : undefined}>
            <TemplatePreview template={template} colors={colors} drawing={drawing} />
            <div className="flex flex-1 flex-col p-5">
                <div className="mb-1 flex items-start justify-between gap-2">
                    <h3 className="m-0 min-w-0 text-sm font-semibold [overflow-wrap:anywhere]" style={{ color: 'var(--vora-text-primary)' }}>{template.name}</h3>
                    <div className="flex shrink-0 gap-1.5">
                        <HealthBadge tone={template.isBuiltIn ? 'neutral' : 'info'} showDot={false}>{template.isBuiltIn ? 'Built-in' : 'Custom'}</HealthBadge>
                        {isDefault && <HealthBadge tone="ok">Default</HealthBadge>}
                    </div>
                </div>
                {template.description && <p className="m-0 text-xs" style={{ color: 'var(--vora-text-muted)' }}>{template.description}</p>}
                {note && <p className="m-0 mt-2 text-xs" style={{ color: 'var(--vora-text-secondary)' }}>{note}</p>}
                {warnings.length > 0 && (
                    <ul className="m-0 mt-2 list-none space-y-1 p-0 text-xs" style={{ color: 'var(--vora-warning-text)' }}>
                        {warnings.map(warning => <li key={warning}>{warning}</li>)}
                    </ul>
                )}
                <div className="mt-auto pt-4">
                    <div className="flex flex-wrap items-center gap-2 border-t pt-3" style={{ borderColor: 'var(--vora-border-subtle)' }}>
                        {actions.map(({ label, onClick, isDanger }) => (
                            <Button
                                key={label}
                                type="button"
                                onClick={onClick}
                                disabled={isBusy}
                                aria-label={`${label} ${template.name}`}
                                variant={isDanger ? 'danger-soft' : 'secondary'} size="xs"
                            >
                                {label}
                            </Button>
                        ))}
                        {isDefault
                            ? <span className="ml-auto text-xs font-semibold" style={{ color: 'var(--vora-text-muted)' }}>{defaultLabel}</span>
                            : (
                                <Button
                                    type="button"
                                    onClick={onSetDefault}
                                    disabled={isBusy}
                                    aria-label={`Set ${template.name} as default`}
                                    variant="primary" size="xs" className="ml-auto"
                                >
                                    Set as default
                                </Button>
                            )}
                    </div>
                </div>
            </div>
        </div>
    );
}
