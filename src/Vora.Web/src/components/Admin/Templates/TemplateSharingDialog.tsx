import { useEffect, useState } from 'react';
import { clientTemplateService, templateErrorMessage, type AdminTemplateVM, type TemplateSharing } from '../../../api/System/clientTemplateService';
import { userService, type UserVM } from '../../../api/Users/userService';
import { Modal } from '../../Common/Modal';

interface TemplateSharingDialogProps {
    item: AdminTemplateVM;
    /** The server default has to stay shared with everyone. */
    isDefault: boolean;
    serverId?: string;
    onClose: () => void;
    onSaved: (item: AdminTemplateVM) => void;
}

const toggled = (ids: string[], id: string) => (ids.includes(id) ? ids.filter(other => other !== id) : [...ids, id]);
const CHECKBOX = 'h-4 w-4 cursor-pointer accent-[var(--vora-accent-500)]';

export default function TemplateSharingDialog({ item, isDefault, serverId, onClose, onSaved }: TemplateSharingDialogProps) {
    const [sharing, setSharing] = useState<TemplateSharing>(item.sharing);
    const [users, setUsers] = useState<UserVM[] | null>(null);
    const [isSaving, setIsSaving] = useState(false);
    const [problem, setProblem] = useState<string | null>(null);

    useEffect(() => {
        let cancelled = false;
        userService.getAllUsers(serverId)
            .then(all => { if (!cancelled) setUsers(all); })
            .catch(() => { if (!cancelled) setProblem('The accounts could not be loaded. Close this and try again.'); });
        return () => { cancelled = true; };
    }, [serverId]);

    const save = async () => {
        setIsSaving(true);
        setProblem(null);
        try {
            onSaved(await clientTemplateService.setSharing(item.template.id, sharing, serverId));
        } catch (err) {
            setProblem(templateErrorMessage(err));
            setIsSaving(false);
        }
    };

    return (
        <Modal isOpen onClose={onClose} size="lg" surface="light" label={`Share ${item.template.name}`} closeOnBackdropClick={!isSaving}>
            <div className="p-6">
                <h2 className="m-0 mb-1 text-xl font-semibold" style={{ color: 'var(--vora-text-primary)' }}>Share {item.template.name}</h2>
                <p className="m-0 mb-5 text-sm" style={{ color: 'var(--vora-text-muted)' }}>
                    People you share it with can pick it on every device. Admin profiles can always use it, so you can try it first.
                </p>

                <div className="space-y-2 text-sm" style={{ color: 'var(--vora-text-primary)' }}>
                    <label className="flex cursor-pointer items-center gap-3">
                        <input type="radio" name="sharing" checked={sharing.everyone} onChange={() => setSharing({ ...sharing, everyone: true })} className={CHECKBOX} />
                        Everyone on this server
                    </label>
                    <label className="flex cursor-pointer items-center gap-3">
                        <input type="radio" name="sharing" checked={!sharing.everyone} disabled={isDefault} onChange={() => setSharing({ ...sharing, everyone: false })} className={CHECKBOX} />
                        Only the people picked here
                    </label>
                    {isDefault && (
                        <p className="m-0 pl-7 text-xs" style={{ color: 'var(--vora-text-muted)' }}>
                            This is the server default, so it has to be shared with everyone. Set another template as the default to limit this one.
                        </p>
                    )}
                </div>

                {!sharing.everyone && (
                    <div className="mt-4 max-h-80 overflow-y-auto rounded-lg border" style={{ borderColor: 'var(--vora-border-subtle)' }}>
                        {users === null && !problem && <div className="vora-skeleton h-24" />}
                        {users?.map(user => {
                            const wholeAccount = sharing.accountIds.includes(user.id);
                            return (
                                <fieldset key={user.id} className="m-0 border-0 border-b p-3 last:border-b-0" style={{ borderColor: 'var(--vora-border-subtle)' }}>
                                    <label className="flex cursor-pointer items-center gap-3 text-sm font-semibold" style={{ color: 'var(--vora-text-primary)' }}>
                                        <input
                                            type="checkbox"
                                            checked={wholeAccount}
                                            onChange={() => setSharing({ ...sharing, accountIds: toggled(sharing.accountIds, user.id) })}
                                            className={CHECKBOX}
                                        />
                                        {user.displayName}
                                        <span className="text-xs font-normal" style={{ color: 'var(--vora-text-muted)' }}>every profile</span>
                                    </label>
                                    <div className="mt-2 flex flex-wrap gap-x-5 gap-y-2 pl-7">
                                        {user.profiles.map(profile => (
                                            <label key={profile.id} className="flex cursor-pointer items-center gap-2 text-sm" style={{ color: 'var(--vora-text-secondary)' }}>
                                                <input
                                                    type="checkbox"
                                                    checked={wholeAccount || sharing.profileIds.includes(profile.id)}
                                                    disabled={wholeAccount}
                                                    onChange={() => setSharing({ ...sharing, profileIds: toggled(sharing.profileIds, profile.id) })}
                                                    className={CHECKBOX}
                                                />
                                                {profile.name}
                                            </label>
                                        ))}
                                    </div>
                                </fieldset>
                            );
                        })}
                    </div>
                )}

                {problem && <p role="alert" className="m-0 mt-4 text-sm" style={{ color: 'var(--vora-danger-text)' }}>{problem}</p>}

                <div className="mt-6 flex justify-end gap-2">
                    <button type="button" onClick={onClose} disabled={isSaving} className="vora-button-secondary disabled:opacity-50">Cancel</button>
                    <button type="button" onClick={() => void save()} disabled={isSaving} className="vora-button-primary cursor-pointer disabled:opacity-50">
                        {isSaving ? 'Saving…' : 'Save'}
                    </button>
                </div>
            </div>
        </Modal>
    );
}
