import { useCallback, useEffect, useState } from 'react';
import { invitationsAdminService, type Invitation } from '../../../api/Auth/invitationsAdminService';
import type { AccessTemplateVM } from '../../../api/Users/accessTemplateService';
import { defaultTemplate, initialTemplateId } from './accessTemplates';
import TemplatePicker from './TemplatePicker';
import { authService } from '../../../api/Auth/authService';
import { useDialog } from '../../../dialogs';
import { Modal, ModalBody, ModalFooter, ModalHeader } from '../../Common/Modal';

function formatTimestamp(value: string): string {
    try {
        return new Date(value).toLocaleString();
    } catch {
        return value;
    }
}

const MAX_EXPIRES_IN_DAYS = 60;

function clampDays(value: string): number {
    return Math.max(1, Math.min(MAX_EXPIRES_IN_DAYS, parseInt(value, 10) || 7));
}

function formatRelativeExpiry(value: string): string {
    const expiresAt = new Date(value).getTime();
    const diffMs = expiresAt - Date.now();
    if (diffMs <= 0) return 'expired';
    const diffMinutes = Math.round(diffMs / 60_000);
    if (diffMinutes < 60) return `in ${diffMinutes} min`;
    const diffHours = Math.round(diffMinutes / 60);
    if (diffHours < 48) return `in ${diffHours} hr`;
    const diffDays = Math.round(diffHours / 24);
    return `in ${diffDays} days`;
}

interface InvitationsPanelProps {
    serverId?: string;
    templates: AccessTemplateVM[];
    refreshKey?: number;
}

// An invitation saved without a template, or whose template was deleted, takes the default
// one when it is accepted.
function invitationTemplateName(invitation: Invitation, templates: AccessTemplateVM[]): string {
    const picked = templates.find(t => t.id === invitation.accessTemplateId);
    if (picked) return picked.name;
    const fallback = defaultTemplate(templates);
    return fallback ? `${fallback.name} (default)` : 'None';
}

// The invitations still waiting to be accepted, and sending one with its own expiry.
// It sits under the sign-up card on Users & Access → Sign-up & invitations; it was a page
// of its own, Email Invitations, that only listed what the card had sent.
export default function InvitationsPanel({ serverId, templates, refreshKey = 0 }: InvitationsPanelProps) {
    const dialog = useDialog();

    const [invitations, setInvitations] = useState<Invitation[]>([]);
    const [emailEnabled, setEmailEnabled] = useState(false);
    const [loading, setLoading] = useState(true);
    const [modalOpen, setModalOpen] = useState(false);

    const [inviteEmail, setInviteEmail] = useState('');
    const [expiresInDays, setExpiresInDays] = useState(7);
    const [templateId, setTemplateId] = useState('');
    const [isSending, setIsSending] = useState(false);
    const [feedback, setFeedback] = useState<{ kind: 'success' | 'error' | 'warning'; message: string } | null>(null);

    const [extending, setExtending] = useState<Invitation | null>(null);
    const [extendDays, setExtendDays] = useState(7);
    const [isExtending, setIsExtending] = useState(false);

    const loadData = useCallback(async () => {
        setLoading(true);
        try {
            const [list, setupStatus] = await Promise.all([
                invitationsAdminService.list(serverId).catch(() => [] as Invitation[]),
                authService.getSetupStatus(serverId).catch(() => null),
            ]);
            setInvitations(list);
            setEmailEnabled(setupStatus?.emailEnabled ?? false);
        } finally {
            setLoading(false);
        }
    }, [serverId]);

    useEffect(() => {
        void loadData();
    }, [loadData, refreshKey]);

    const handleOpenInviteModal = () => {
        setInviteEmail('');
        setExpiresInDays(7);
        setTemplateId(initialTemplateId(templates));
        setFeedback(null);
        setModalOpen(true);
    };

    const handleSendInvite = async (e: React.FormEvent) => {
        e.preventDefault();
        if (!inviteEmail.trim()) return;
        setIsSending(true);
        setFeedback(null);
        try {
            const result = await invitationsAdminService.create(inviteEmail.trim(), expiresInDays, templateId || null, serverId);
            if (result.emailSent) {
                setFeedback({ kind: 'success', message: `Invitation sent to ${result.invitation.email}.` });
            } else {
                setFeedback({ kind: 'warning', message: `Invitation created, but email delivery failed: ${result.message ?? 'unknown error'}. The link is still valid; you can revoke and re-send.` });
            }
            await loadData();
        } catch (err) {
            const message = (err as { response?: { status?: number; data?: { message?: string } } })?.response;
            if (message?.status === 409) {
                setFeedback({ kind: 'error', message: message?.data?.message ?? 'An account already exists for that email.' });
            } else {
                setFeedback({ kind: 'error', message: message?.data?.message ?? 'Failed to create invitation.' });
            }
        } finally {
            setIsSending(false);
        }
    };

    const handleOpenExtend = (invitation: Invitation) => {
        setExtendDays(7);
        setExtending(invitation);
    };

    const handleExtend = async (e: React.FormEvent) => {
        e.preventDefault();
        if (!extending) return;
        setIsExtending(true);
        try {
            await invitationsAdminService.setExpiry(extending.id, extendDays, serverId);
            setExtending(null);
            await loadData();
        } catch {
            await dialog.alert({ title: 'Error', message: 'Failed to extend the invitation.' });
        } finally {
            setIsExtending(false);
        }
    };

    const handleRevoke = async (invitation: Invitation) => {
        const confirmed = await dialog.confirm({
            title: 'Revoke invitation?',
            message: `The link sent to ${invitation.email} will stop working immediately.`,
            confirmText: 'Revoke',
            cancelText: 'Cancel',
            tone: 'danger',
        });
        if (!confirmed) return;
        try {
            await invitationsAdminService.revoke(invitation.id, serverId);
            await loadData();
        } catch {
            await dialog.alert({ title: 'Error', message: 'Failed to revoke the invitation.' });
        }
    };

    return (
        <div className="space-y-4">
            {!emailEnabled && !loading && (
                <div className="vora-card p-5">
                    <h3 className="text-base font-semibold text-[var(--vora-text-primary)] mb-1">Email isn't enabled</h3>
                    <p className="text-sm text-[var(--vora-text-secondary)]">
                        Invitations are delivered by email, so you'll need to enable and configure SMTP before you can send any. Open <span className="font-semibold text-[var(--vora-text-primary)]">System Settings → Email</span> to set it up.
                    </p>
                </div>
            )}

                <section className="vora-card p-0 overflow-hidden">
                    <header className="px-6 py-4 border-b border-[var(--vora-border-subtle)] flex flex-wrap items-start justify-between gap-3">
                        <div>
                            <h2 className="text-base font-semibold text-[var(--vora-text-primary)]">Email invitations</h2>
                            <p className="text-xs text-[var(--vora-text-muted)] mt-0.5">Waiting to be accepted. An invitation goes away when it's accepted or when it expires.</p>
                        </div>
                        <button
                            type="button"
                            onClick={handleOpenInviteModal}
                            disabled={!emailEnabled}
                            className="vora-button-secondary text-xs disabled:opacity-50 disabled:cursor-not-allowed cursor-pointer"
                        >
                            New invitation
                        </button>
                    </header>

                    {loading ? (
                        <div className="p-6"><div className="vora-skeleton h-24" /></div>
                    ) : invitations.length === 0 ? (
                        <div className="p-8 text-center text-sm text-[var(--vora-text-muted)]">
                            No outstanding invitations.
                        </div>
                    ) : (
                        <div className="overflow-x-auto">
                            <table className="w-full text-sm max-md:min-w-[36rem]">
                                <thead>
                                    <tr className="text-[10px] font-bold uppercase tracking-wider text-[var(--vora-text-muted)] border-b border-[var(--vora-border-subtle)]">
                                        <th className="text-left py-3 pl-6 pr-3">Email</th>
                                        <th className="text-left py-3 pr-3">Created</th>
                                        <th className="text-left py-3 pr-3">Expires</th>
                                        {templates.length > 0 && <th className="text-left py-3 pr-3">Template</th>}
                                        <th className="text-right py-3 pr-6">Actions</th>
                                    </tr>
                                </thead>
                                <tbody>
                                    {invitations.map(invitation => (
                                        <tr key={invitation.id} className="border-b border-[var(--vora-border-subtle)] last:border-b-0">
                                            <td className="py-3 pl-6 pr-3 font-mono text-[var(--vora-text-primary)]">{invitation.email}</td>
                                            <td className="py-3 pr-3 text-[var(--vora-text-secondary)]">{formatTimestamp(invitation.createdAt)}</td>
                                            <td className="py-3 pr-3 text-[var(--vora-text-secondary)]">{formatRelativeExpiry(invitation.expiresAt)} <span className="text-[var(--vora-text-muted)]">({formatTimestamp(invitation.expiresAt)})</span></td>
                                            {templates.length > 0 && <td className="py-3 pr-3 text-[var(--vora-text-secondary)]">{invitationTemplateName(invitation, templates)}</td>}
                                            <td className="py-3 pr-6 text-right whitespace-nowrap">
                                                <button
                                                    type="button"
                                                    onClick={() => handleOpenExtend(invitation)}
                                                    className="text-sm text-[var(--vora-accent-text)] hover:underline cursor-pointer mr-4"
                                                >
                                                    Extend
                                                </button>
                                                <button
                                                    type="button"
                                                    onClick={() => handleRevoke(invitation)}
                                                    className="text-sm text-[var(--vora-danger-text)] hover:underline cursor-pointer"
                                                >
                                                    Revoke
                                                </button>
                                            </td>
                                        </tr>
                                    ))}
                                </tbody>
                            </table>
                        </div>
                    )}
                </section>

            <Modal isOpen={modalOpen} onClose={() => setModalOpen(false)} size="md" surface="light">
                <form onSubmit={handleSendInvite}>
                    <ModalHeader
                        surface="light"
                        title="Send invitation"
                        subtitle="The recipient will get an email with a single-use link to register."
                        onClose={() => setModalOpen(false)}
                        closeDisabled={isSending}
                    />
                    <ModalBody>
                        <div className="space-y-5">
                            <div>
                                <label className="block text-xs font-bold uppercase tracking-widest text-[var(--vora-text-muted)] mb-1.5">Email</label>
                                <input
                                    autoFocus
                                    type="email"
                                    required
                                    value={inviteEmail}
                                    onChange={e => setInviteEmail(e.target.value)}
                                    placeholder="friend@example.com"
                                    className="vora-input w-full"
                                />
                            </div>
                            <div>
                                <label className="block text-xs font-bold uppercase tracking-widest text-[var(--vora-text-muted)] mb-1.5">Expires in (days)</label>
                                <input
                                    type="number"
                                    min={1}
                                    max={MAX_EXPIRES_IN_DAYS}
                                    value={expiresInDays}
                                    onChange={e => setExpiresInDays(clampDays(e.target.value))}
                                    className="vora-input w-32"
                                />
                                <p className="text-xs text-[var(--vora-text-muted)] mt-1.5">Default is 7 days. Maximum 60.</p>
                            </div>
                            <TemplatePicker id="invitation-template" templates={templates} value={templateId} onChange={setTemplateId} />

                            {feedback && (
                                <div className={`px-3 py-2 rounded text-sm ${
                                    feedback.kind === 'success' ? 'bg-[var(--vora-success-soft)] text-[var(--vora-success-text)]' :
                                    feedback.kind === 'warning' ? 'bg-[var(--vora-accent-soft)] text-[var(--vora-accent-text)]' :
                                    'bg-[var(--vora-danger-soft)] text-[var(--vora-danger-text)]'
                                }`}>
                                    {feedback.message}
                                </div>
                            )}
                        </div>
                    </ModalBody>
                    <ModalFooter surface="light">
                        <div className="flex justify-end gap-2">
                            <button
                                type="button"
                                onClick={() => setModalOpen(false)}
                                disabled={isSending}
                                className="vora-button-secondary"
                            >
                                Close
                            </button>
                            <button
                                type="submit"
                                disabled={isSending}
                                className="vora-button-primary"
                            >
                                {isSending ? 'Sending…' : 'Send invitation'}
                            </button>
                        </div>
                    </ModalFooter>
                </form>
            </Modal>

            <Modal isOpen={extending !== null} onClose={() => setExtending(null)} size="sm" surface="light">
                <form onSubmit={handleExtend}>
                    <ModalHeader
                        surface="light"
                        title="Extend invitation"
                        subtitle={extending ? `For ${extending.email}. The link already sent keeps working, and no new email is sent.` : undefined}
                        onClose={() => setExtending(null)}
                        closeDisabled={isExtending}
                    />
                    <ModalBody>
                        <label htmlFor="invitation-extend-days" className="block text-xs font-bold uppercase tracking-widest text-[var(--vora-text-muted)] mb-1.5">Expires in (days from now)</label>
                        <input
                            id="invitation-extend-days"
                            autoFocus
                            type="number"
                            min={1}
                            max={MAX_EXPIRES_IN_DAYS}
                            value={extendDays}
                            onChange={e => setExtendDays(clampDays(e.target.value))}
                            className="vora-input w-32"
                        />
                        <p className="text-xs text-[var(--vora-text-muted)] mt-1.5">
                            New expiry: {formatTimestamp(new Date(Date.now() + extendDays * 86_400_000).toISOString())}. Maximum {MAX_EXPIRES_IN_DAYS} days.
                        </p>
                    </ModalBody>
                    <ModalFooter surface="light">
                        <div className="flex justify-end gap-2">
                            <button type="button" onClick={() => setExtending(null)} disabled={isExtending} className="vora-button-secondary">Cancel</button>
                            <button type="submit" disabled={isExtending} className="vora-button-primary">{isExtending ? 'Saving…' : 'Extend'}</button>
                        </div>
                    </ModalFooter>
                </form>
            </Modal>
        </div>
    );
}
