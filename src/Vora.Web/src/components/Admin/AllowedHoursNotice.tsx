import { useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { allowedHoursNoticeService, type AllowedHoursNoticeVM } from '../../api/System/allowedHoursNoticeService';
import { userIdForServer } from '../../api/client';
import { SessionKeys } from '../../utils/storageKeys';
import { Modal } from '../Common/Modal';
import Button from '../Client/Primitives/Button';
import { resolveAdminPath } from './Shell/adminNavData';

const wasClosed = (key: string): boolean => {
    try {
        return sessionStorage.getItem(key) === 'true';
    } catch {
        return false;
    }
};

const rememberClosed = (key: string) => {
    try {
        sessionStorage.setItem(key, 'true');
    } catch {
        /* storage unavailable: the notice may show again this session */
    }
};

export default function AllowedHoursNotice({ serverId }: { serverId?: string }) {
    const sessionKey = SessionKeys.allowedHoursNoticeClosed(serverId ?? 'local');
    const [notice, setNotice] = useState<AllowedHoursNoticeVM | null>(null);
    const [failed, setFailed] = useState(false);
    const ownAccountId = userIdForServer(serverId);

    useEffect(() => {
        if (wasClosed(sessionKey)) return;
        let gone = false;
        allowedHoursNoticeService.get(serverId)
            .then(loaded => { if (!gone) setNotice(loaded); })
            .catch(() => { /* An older server has no such notice. */ });
        return () => {
            gone = true;
            setNotice(null);
        };
    }, [serverId, sessionKey]);

    // Closed without an answer, or to change something, it comes back at the next visit.
    const close = () => {
        rememberClosed(sessionKey);
        setNotice(null);
    };

    const dismiss = async () => {
        try {
            await allowedHoursNoticeService.dismiss(serverId);
            close();
        } catch {
            setFailed(true);
        }
    };

    const isOwn = (accountId: string) => accountId.toLowerCase() === ownAccountId?.toLowerCase();
    const accountPath = serverId ? `/server/${serverId}/account` : '/account';
    const link = 'text-[var(--vora-accent-text)] underline underline-offset-2';

    return (
        <Modal isOpen={!!notice && notice.profiles.length > 0} onClose={close} size="lg" label="Allowed hours now count">
            <div className="flex flex-col gap-4 p-6">
                <h2 className="text-lg font-semibold text-[var(--vora-text-primary)]">Allowed hours now count</h2>
                <p className="text-sm text-[var(--vora-text-secondary)]">
                    Until this version, Vora saved a profile's allowed hours but didn't hold every app to them. Now it does: outside its hours a profile can't browse or play anything, and whatever is playing stops. These profiles already have hours:
                </p>
                <ul className="max-h-60 space-y-1.5 overflow-y-auto text-sm text-[var(--vora-text-primary)]">
                    {notice?.profiles.map(profile => (
                        <li key={profile.profileId}>
                            {isOwn(profile.accountId)
                                ? <Link to={`${accountPath}?schedule=${profile.profileId}`} onClick={close} className={link}>{profile.profileName}</Link>
                                : <>{profile.profileName} <span className="text-[var(--vora-text-muted)]">on {profile.accountName}'s account, which sets them in its own account settings</span></>}
                        </li>
                    ))}
                </ul>
                <p className="text-sm text-[var(--vora-text-secondary)]">
                    Hours saved before this version are read in the server's time zone, now <strong>{notice?.timeZone}</strong>. <Link to={resolveAdminPath('/admin/settings', serverId)} onClick={close} className={link}>Change the server time zone</Link>
                </p>
                {failed && <p role="alert" className="text-sm text-[var(--vora-danger-text)]">That could not be saved. Try again.</p>}
                <div className="flex flex-wrap justify-end gap-2">
                    <Button type="button" onClick={close}>Remind me later</Button>
                    <Button type="button" onClick={() => void dismiss()} variant="primary" autoFocus>Got it</Button>
                </div>
            </div>
        </Modal>
    );
}
