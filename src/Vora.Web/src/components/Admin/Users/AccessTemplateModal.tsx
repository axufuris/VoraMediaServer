import { useState } from 'react';
import type { IptvPlaylistVM } from '../../../api/Iptv/iptvAdminService';
import type { LibrarySummary } from '../../../api/Media/libraryService';
import type { AccessGrant, AccessTemplateVM, SaveAccessTemplateRequest } from '../../../api/Users/accessTemplateService';
import { resolveReason } from '../../../utils/apiError';
import { Modal, ModalHeader } from '../../Common/Modal';
import AccessFields from './AccessFields';
import { NEW_ACCOUNT_GRANT, grantOf, templateRequest } from './accessTemplates';

const NAME_LENGTH = 100;
const DESCRIPTION_LENGTH = 500;

interface AccessTemplateModalProps {
    template: AccessTemplateVM | null;
    libraries: LibrarySummary[];
    iptvPlaylists: IptvPlaylistVM[];
    onSave: (request: SaveAccessTemplateRequest) => Promise<void>;
    onClose: () => void;
}

// A new template, or one being changed. Saving a change gives the new access to every
// account on the template at once.
export default function AccessTemplateModal({ template, libraries, iptvPlaylists, onSave, onClose }: AccessTemplateModalProps) {
    const [name, setName] = useState(template?.name ?? '');
    const [description, setDescription] = useState(template?.description ?? '');
    const [isDefault, setIsDefault] = useState(template?.isDefault ?? false);
    const [grant, setGrant] = useState<AccessGrant>(() => grantOf(template ?? NEW_ACCOUNT_GRANT));
    const [saving, setSaving] = useState(false);
    const [error, setError] = useState<string | null>(null);

    const accounts = template?.accountCount ?? 0;
    const canSave = name.trim() !== '' && !saving;

    const handleSubmit = async (e: React.SyntheticEvent) => {
        e.preventDefault();
        if (!canSave) return;
        setSaving(true);
        setError(null);
        try {
            await onSave(templateRequest(name, description, isDefault, grant));
        } catch (err) {
            setError(resolveReason(err) ?? 'Could not save the template.');
        } finally {
            setSaving(false);
        }
    };

    return (
        <Modal isOpen onClose={onClose} size="2xl" surface="light" cardClassName="p-8">
            <ModalHeader
                title={template ? `Edit template: ${template.name}` : 'New access template'}
                onClose={onClose}
                closeDisabled={saving}
                bordered={false}
                surface="light"
            />
            <div className="border-b border-[var(--vora-border-subtle)] mb-5" />

            <form onSubmit={handleSubmit} className="space-y-6">
                <div className="grid gap-4 sm:grid-cols-2">
                    <div>
                        <label htmlFor="template-name" className="block text-xs font-bold uppercase tracking-widest text-[var(--vora-text-muted)] mb-1.5">Name</label>
                        <input
                            id="template-name"
                            autoFocus
                            value={name}
                            maxLength={NAME_LENGTH}
                            onChange={e => setName(e.target.value)}
                            placeholder="Family, Kids, Friends…"
                            className="vora-input w-full"
                        />
                    </div>
                    <div>
                        <label htmlFor="template-description" className="block text-xs font-bold uppercase tracking-widest text-[var(--vora-text-muted)] mb-1.5">Description <span className="normal-case font-normal tracking-normal">(optional)</span></label>
                        <input
                            id="template-description"
                            value={description}
                            maxLength={DESCRIPTION_LENGTH}
                            onChange={e => setDescription(e.target.value)}
                            placeholder="Who it's for"
                            className="vora-input w-full"
                        />
                    </div>
                </div>

                <label className="flex items-start gap-3 cursor-pointer select-none">
                    <input type="checkbox" checked={isDefault} onChange={e => setIsDefault(e.target.checked)} className="w-4 h-4 accent-[var(--vora-accent-500)] mt-0.5" />
                    <span className="flex flex-col">
                        <span className="text-sm font-medium text-[var(--vora-text-primary)]">Give this to new accounts</span>
                        <span className="text-xs text-[var(--vora-text-muted)] mt-0.5">People who sign up, accept an invitation or sign in with a provider for the first time get this template, unless you pick another one. Only one template can be the default.</span>
                    </span>
                </label>

                <AccessFields value={grant} onChange={setGrant} libraries={libraries} iptvPlaylists={iptvPlaylists} />

                {template && accounts > 0 && (
                    <p className="text-xs text-[var(--vora-text-muted)]">
                        Saving changes the access of the {accounts === 1 ? 'account' : `${accounts} accounts`} on this template, and signs {accounts === 1 ? 'it' : 'them'} in again with the new access.
                    </p>
                )}
                {error && <p role="alert" className="text-sm text-[var(--vora-danger-text)]">{error}</p>}

                <div className="flex justify-end gap-2">
                    <button type="button" onClick={onClose} disabled={saving} className="vora-button-secondary">Cancel</button>
                    <button type="submit" disabled={!canSave} className="vora-button-primary disabled:opacity-50">
                        {saving ? 'Saving…' : template ? 'Save template' : 'Create template'}
                    </button>
                </div>
            </form>
        </Modal>
    );
}
