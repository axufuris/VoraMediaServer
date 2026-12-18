import { useState } from 'react';
import { type LibrarySummary } from '../../api/Media/libraryService';
import { type IptvPlaylistVM } from '../../api/Iptv/iptvAdminService';
import type { AccessGrant } from '../../api/Users/accessTemplateService';
import { type UserVM } from '../../api/Users/userService';
import { Modal, ModalHeader } from '../Common/Modal';
import AccessFields from './Users/AccessFields';
import { grantOf } from './Users/accessTemplates';

interface UserAccessModalProps {
    user: UserVM;
    libraries: LibrarySummary[];
    iptvPlaylists: IptvPlaylistVM[];
    templateName?: string | null;
    onSave: (grant: AccessGrant) => Promise<void>;
    onClose: () => void;
}

export default function UserAccessModal({ user, libraries, iptvPlaylists, templateName, onSave, onClose }: UserAccessModalProps) {
    const [grant, setGrant] = useState<AccessGrant>(() => grantOf(user));
    const [isSaving, setIsSaving] = useState(false);

    const handleSubmit = async (e: React.SyntheticEvent) => {
        e.preventDefault();
        setIsSaving(true);
        try {
            await onSave(user.isAdmin ? { ...grant, canTimeshiftIptv: true, canRecordLiveTv: true } : grant);
        } finally {
            setIsSaving(false);
        }
    };

    return (
        <Modal
            isOpen={true}
            onClose={onClose}
            size="2xl"
            surface="light"
            cardClassName="p-8"
        >
            <ModalHeader
                title={`Account Access: ${user.displayName}`}
                onClose={onClose}
                closeDisabled={isSaving}
                bordered={false}
                surface="light"
            />
            <div className="border-b border-[var(--vora-border-subtle)] mb-4" />

            {templateName && (
                <p role="note" className="mb-5 -mt-1 text-sm text-[var(--vora-text-secondary)] bg-[var(--vora-bg-sunken)] border border-[var(--vora-border-subtle)] rounded-[var(--vora-radius-md)] px-3 py-2">
                    This account follows the <strong className="text-[var(--vora-text-primary)]">{templateName}</strong> template. Saving here gives it access of its own: later changes to the template won't reach it.
                </p>
            )}

            <form onSubmit={handleSubmit}>
                <div className="mb-6">
                    <AccessFields value={grant} onChange={setGrant} libraries={libraries} iptvPlaylists={iptvPlaylists} isAdmin={user.isAdmin} />
                </div>

                <div className="pt-4">
                    <button type="submit" disabled={isSaving} className="vora-button-primary w-full">
                        {isSaving ? 'Saving…' : 'Save access levels'}
                    </button>
                </div>
            </form>
        </Modal>
    );
}
