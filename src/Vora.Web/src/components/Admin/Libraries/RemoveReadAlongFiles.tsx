import { useState } from 'react';
import { readAlongService } from '../../../api/Books/readAlongService';
import { useDialog } from '../../../dialogs';
import { errorDetail } from '../../../utils/apiError';
import Button from '../../Client/Primitives/Button';

export default function RemoveReadAlongFiles({ libraryId, serverId }: { libraryId: string; serverId?: string }) {
    const dialog = useDialog();
    const [busy, setBusy] = useState(false);

    const remove = async () => {
        const sure = await dialog.confirm({
            title: 'Remove read-along files from the folders?',
            message: "This deletes the small files Vora saved next to this library's e-books. The books and the timings in Vora's own folder stay. If saving beside the books is still on, the files are written again after the next scan.",
            confirmText: 'Remove',
            tone: 'danger',
        });
        if (!sure) return;
        setBusy(true);
        try {
            const removed = await readAlongService.removeFilesBesideBooks(libraryId, serverId);
            await dialog.alert({ title: 'Read-along files removed', message: removed === 1 ? 'Removed 1 file.' : `Removed ${removed.toLocaleString()} files.` });
        } catch (error) {
            await dialog.alert({ title: "Couldn't remove the files", message: errorDetail(error, 'Try again in a moment.'), tone: 'danger' });
        } finally {
            setBusy(false);
        }
    };

    return <Button type="button" size="sm" disabled={busy} onClick={() => { void remove(); }}>Remove read-along files from this library&apos;s folders</Button>;
}
