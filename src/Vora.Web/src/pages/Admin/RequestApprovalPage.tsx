import { useCallback, useEffect, useState } from 'react';
import { useNavigate, useParams } from 'react-router-dom';
import { requestApprovalService, type RequestApprovalMode, type RequestApprovalRules, type RequestApprovalSettings } from '../../api/Discovery/requestApprovalService';
import PageHeader from '../../components/Admin/Primitives/PageHeader';
import { useActionToast } from '../../components/Admin/Primitives/ActionToast';
import { resolveAdminPath } from '../../components/Admin/Shell/adminNavData';
import ApprovalCheckPanel from '../../components/Admin/Requests/ApprovalCheckPanel';
import ApprovalModePicker from '../../components/Admin/Requests/ApprovalModePicker';
import ApprovalRulesEditor from '../../components/Admin/Requests/ApprovalRulesEditor';
import { MODE_TEXT, copyRules, sameRules } from '../../components/Admin/Requests/approvalText';
import { useDialog } from '../../dialogs';

export default function RequestApprovalPage() {
    const { serverId } = useParams<{ serverId?: string }>();
    const navigate = useNavigate();
    const dialog = useDialog();
    const { toast, showToast } = useActionToast();
    const [settings, setSettings] = useState<RequestApprovalSettings | null>(null);
    const [mode, setMode] = useState<RequestApprovalMode>('Manual');
    const [rules, setRules] = useState<RequestApprovalRules | null>(null);
    const [loadFailed, setLoadFailed] = useState(false);
    const [isSaving, setIsSaving] = useState(false);

    const show = useCallback((loaded: RequestApprovalSettings) => {
        setSettings(loaded);
        setMode(loaded.mode);
        setRules(copyRules(loaded.rules));
    }, []);

    useEffect(() => {
        requestApprovalService.getSettings(serverId)
            .then(show)
            .catch(() => setLoadFailed(true));
    }, [serverId, show]);

    const isDirty = !!settings && !!rules && (mode !== settings.mode || !sameRules(rules, settings.rules));
    const isRecommended = !!settings && !!rules && mode === settings.recommendedMode && sameRules(rules, settings.recommended);
    const isDefault = !!settings && !!rules && mode === settings.defaultMode && sameRules(rules, settings.recommended);

    const applyRecommended = () => {
        if (!settings) return;
        setMode(settings.recommendedMode);
        setRules(copyRules(settings.recommended));
        showToast('Recommended settings applied. Save to keep them.');
    };

    const resetToDefaults = () => {
        if (!settings) return;
        setMode(settings.defaultMode);
        setRules(copyRules(settings.recommended));
        showToast(`Back to Vora's defaults: ${MODE_TEXT[settings.defaultMode].label.toLowerCase()} approval. Save to keep them.`);
    };

    const save = async () => {
        if (!rules) return;
        setIsSaving(true);
        try {
            show(await requestApprovalService.saveSettings(mode, rules, serverId));
            showToast('Request approval settings saved.');
        } catch {
            await dialog.alert('The request approval settings could not be saved.');
        } finally {
            setIsSaving(false);
        }
    };

    return (
        <div data-vora-page="">
            <PageHeader
                title="Request Approval"
                description="Decide which requests are sent to Radarr and Sonarr straight away and which wait for you in the Request Queue."
                breadcrumb={(
                    <button type="button" onClick={() => navigate(resolveAdminPath('/admin/requests', serverId))} className="cursor-pointer hover:text-[var(--vora-text-primary)]">
                        Request Queue
                    </button>
                )}
                actions={settings && (
                    <>
                        <button type="button" onClick={resetToDefaults} disabled={isDefault} className="vora-button-secondary">Reset to defaults</button>
                        <button type="button" onClick={applyRecommended} disabled={isRecommended} className="vora-button-secondary">Apply recommended settings</button>
                        <button type="button" onClick={save} disabled={!isDirty || isSaving} className="vora-button-primary">
                            {isSaving ? 'Saving…' : 'Save'}
                        </button>
                    </>
                )}
            />

            <div className="px-8 max-md:px-4 pb-10 max-w-5xl mx-auto pt-2 space-y-5">
                {loadFailed && (
                    <div role="alert" className="vora-card p-6 text-sm text-[var(--vora-danger-text)]">The request approval settings could not be loaded.</div>
                )}

                {!settings || !rules ? (
                    !loadFailed && <div className="vora-skeleton h-64" />
                ) : (
                    <>
                        {isDirty && (
                            <p role="status" className="text-sm text-[var(--vora-text-secondary)]">You have unsaved changes.</p>
                        )}

                        <section className="vora-card p-6 max-md:p-4">
                            <h3 className="text-base font-semibold text-[var(--vora-text-primary)]">Approval mode</h3>
                            <p className="mt-1 mb-4 text-sm text-[var(--vora-text-secondary)]">
                                Every account follows this unless you give it its own mode under Users &amp; Access.
                            </p>
                            <ApprovalModePicker
                                value={mode}
                                recommended={settings.recommendedMode}
                                recommendedReason={settings.recommendedReasons.mode}
                                onChange={setMode}
                            />
                        </section>

                        {mode !== 'Conditional' && (
                            <p role="note" className="text-sm text-[var(--vora-text-secondary)] bg-[var(--vora-bg-sunken)] border border-[var(--vora-border-subtle)] rounded-[var(--vora-radius-md)] px-3 py-2">
                                These rules are used by accounts you set to Conditional.
                            </p>
                        )}

                        <ApprovalRulesEditor idPrefix="server-approval" rules={rules} settings={settings} onChange={setRules} />

                        <ApprovalCheckPanel serverId={serverId} hasUnsavedChanges={isDirty} />
                    </>
                )}
            </div>
            {toast}
        </div>
    );
}
