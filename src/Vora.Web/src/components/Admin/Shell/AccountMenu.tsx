import { useEffect, useRef, useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { serverVault } from '../../../utils/serverVault';
import { StorageKeys } from '../../../utils/storageKeys';
import { disconnectSignalR } from '../../../hooks/useSignalREvent';
import { useDialog } from '../../../dialogs';
import { forgetDownloads, hasDownloadsHere, SIGN_OUT_REMOVES } from '../../../offline/signOut';
import MenuItem from '../../Client/Primitives/MenuItem';

export default function AccountMenu() {
    const navigate = useNavigate();
    const dialog = useDialog();
    const [open, setOpen] = useState(false);
    const wrapperRef = useRef<HTMLDivElement>(null);

    const active = serverVault.getActiveServer();
    const initial = (active?.name ?? 'V').charAt(0).toUpperCase();

    useEffect(() => {
        if (!open) return;
        const handler = (e: MouseEvent) => {
            if (wrapperRef.current && !wrapperRef.current.contains(e.target as Node)) {
                setOpen(false);
            }
        };
        document.addEventListener('mousedown', handler);
        return () => document.removeEventListener('mousedown', handler);
    }, [open]);

    const signOut = async () => {
        if (await hasDownloadsHere()) {
            if (!await dialog.confirm(`Are you sure you want to sign out? ${SIGN_OUT_REMOVES}`)) return;
            await forgetDownloads();
        }
        serverVault.clearVault();
        localStorage.removeItem(StorageKeys.profileToken);
        disconnectSignalR();
        navigate('/');
        window.location.reload();
    };

    return (
        <div ref={wrapperRef} className="relative">
            <button
                type="button"
                onClick={() => setOpen(o => !o)}
                className="vora-focus-fill w-8 h-8 rounded-full bg-[var(--vora-accent-500)] text-[var(--vora-accent-contrast)] font-semibold text-sm flex items-center justify-center cursor-pointer hover:bg-[var(--vora-accent-hover)] transition-colors"
                title="Account"
            >
                {initial}
            </button>

            {open && (
                <div className="absolute right-0 top-full mt-1 w-56 vora-panel rounded-[var(--vora-shape-panel)] z-50 overflow-hidden p-1">
                    {active && (
                        <div className="px-3 py-2.5 border-b border-[var(--vora-border-subtle)] mb-1">
                            <div className="text-sm font-semibold text-[var(--vora-text-primary)] truncate">{active.name}</div>
                            <div className="text-[11px] text-[var(--vora-text-muted)] truncate">
                                {active.isAdmin ? 'Server admin' : 'Profile'}
                            </div>
                        </div>
                    )}
                    <MenuItem
                        type="button"
                        onClick={() => { setOpen(false); navigate(active ? `/server/${active.id}` : '/'); }}
                        className="rounded-md"
                    >
                        Back to client
                    </MenuItem>
                    <MenuItem
                        type="button"
                        onClick={() => { setOpen(false); signOut(); }}
                        tone="danger" className="rounded-md"
                    >
                        Sign out
                    </MenuItem>
                </div>
            )}
        </div>
    );
}
