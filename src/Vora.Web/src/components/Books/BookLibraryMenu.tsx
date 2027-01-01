import { useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { libraryAdminService } from '../../api/Media/libraryAdminService';
import type { MediaLibrary } from '../../api/Media/libraryService';
import { useDialog } from '../../dialogs';
import { errorDetail } from '../../utils/apiError';
import IconButton from '../Client/Primitives/IconButton';
import MenuItem from '../Client/Primitives/MenuItem';

export default function BookLibraryMenu({ library, serverId }: { library: MediaLibrary; serverId?: string }) {
    const dialog = useDialog();
    const navigate = useNavigate();
    const [open, setOpen] = useState(false);

    const run = async (request: () => Promise<void>, failed: string) => {
        setOpen(false);
        try {
            await request();
        } catch (error) {
            console.error(failed, error);
            await dialog.alert({ title: failed, message: errorDetail(error, 'Please try again'), tone: 'danger' });
        }
    };

    const remove = async () => {
        setOpen(false);
        const confirmed = await dialog.confirm({
            title: 'Delete library?',
            message: 'This will remove all associated media records from Vora. Your physical files on disk will NOT be touched.',
            confirmText: 'Delete',
            tone: 'danger',
        });
        if (!confirmed) return;
        await run(async () => {
            await libraryAdminService.deleteLibrary(library.id, serverId);
            navigate('/');
        }, 'Could not delete the library');
    };

    return (
        <div className="relative inline-block">
            <IconButton shape="square" surface="raised" type="button" onClick={() => setOpen(shown => !shown)} aria-label="Library actions" aria-expanded={open} className="h-10 w-10">
                <svg aria-hidden="true" width="18" height="18" viewBox="0 0 24 24" fill="currentColor"><path d="M12 8c1.1 0 2-.9 2-2s-.9-2-2-2-2 .9-2 2 .9 2 2 2zm0 2c-1.1 0-2 .9-2 2s.9 2 2 2 2-.9 2-2-.9-2-2-2zm0 6c-1.1 0-2 .9-2 2s.9 2 2 2 2-.9 2-2-.9-2-2-2z" /></svg>
            </IconButton>
            {open && (
                <>
                    <div className="fixed inset-0 z-[150]" onClick={() => setOpen(false)} />
                    <div className="vora-panel absolute right-0 z-[200] mt-2 w-56 overflow-hidden rounded-xl">
                        <div className="py-1">
                            <MenuItem type="button" onClick={() => navigate(`/admin/libraries/${library.id}/manage`)}>Edit</MenuItem>
                            <MenuItem type="button" onClick={() => { void run(async () => { await libraryAdminService.triggerScan(library.id, serverId); }, 'Could not start the scan'); }}>Scan library files</MenuItem>
                            <div className="border-t" style={{ borderColor: 'var(--vora-border-subtle)' }} />
                            <MenuItem tone="danger" type="button" className="font-medium" onClick={() => { void remove(); }}>Delete library</MenuItem>
                        </div>
                    </div>
                </>
            )}
        </div>
    );
}
