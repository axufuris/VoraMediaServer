import { useState } from 'react';
import { bookService } from '../../../api/Books/bookService';
import { comicService } from '../../../api/Comics/comicService';
import { useDialog } from '../../../dialogs';
import { isServerAdmin } from '../../../utils/isServerAdmin';
import Button from '../../Client/Primitives/Button';
import AddToCollectionModal from '../../Collections/AddToCollectionModal';
import EditManyModal from './EditManyModal';
import { inTurn } from './inTurn';
import type { HeldReload, Selection } from './useSelection';

export type ManyKind = 'book' | 'comicSeries';

export interface ManyTitle {
    id: string;
    title: string;
}

interface SelectionBarProps {
    kind: ManyKind;
    titles: ManyTitle[];
    libraryId: string;
    selection: Selection;
    whileHeld: HeldReload['whileHeld'];
    serverId?: string;
}

const NOTHING: string[] = [];

export default function SelectionBar({ kind, titles, libraryId, selection, whileHeld, serverId }: SelectionBarProps) {
    const dialog = useDialog();
    const [progress, setProgress] = useState<{ done: number; of: number } | null>(null);
    const [open, setOpen] = useState<'collection' | 'edit' | null>(null);
    const chosen = titles.filter(title => selection.ids.has(title.id));
    const isAdmin = isServerAdmin();
    const isBusy = progress !== null;
    const isIdle = chosen.length === 0 || isBusy;

    const change = async (work: (title: ManyTitle, index: number) => Promise<void>) => {
        setProgress({ done: 0, of: chosen.length });
        await whileHeld(async () => {
            const failed = await inTurn(chosen, work, done => setProgress({ done, of: chosen.length }));
            setProgress(null);
            if (failed.length === 0) {
                selection.stop();
                return;
            }
            selection.choose(failed.map(({ item }) => item.id));
            await dialog.alert({
                title: `${failed.length} of ${chosen.length} couldn't be changed`,
                message: `These are still selected, so you can try them again:\n\n${failed.slice(0, 8).map(({ item }) => item.title).join('\n')}${failed.length > 8 ? `\nand ${failed.length - 8} more` : ''}`,
                tone: 'danger',
            });
        });
    };

    const mark = (finished: boolean) => change(async ({ id }) => {
        if (kind === 'comicSeries') await comicService.markSeries(id, finished, undefined, serverId);
        else await (finished ? bookService.markFinished : bookService.markUnfinished)(id, serverId);
    });

    return (
        <div className="vora-panel sticky top-2 z-[120] mb-6 flex flex-wrap items-center gap-2 rounded-xl px-4 py-3" role="toolbar" aria-label="Selected titles">
            <span className="mr-2 text-sm font-semibold" role="status" style={{ color: 'var(--vora-text-primary)' }}>
                {progress ? `Changing ${Math.min(progress.done + 1, progress.of)} of ${progress.of}…` : `${chosen.length.toLocaleString()} selected`}
            </span>
            <Button type="button" size="xs" disabled={isBusy} onClick={() => selection.choose(chosen.length === titles.length ? NOTHING : titles.map(title => title.id))}>
                {chosen.length === titles.length ? 'Select none' : `Select all ${titles.length.toLocaleString()}`}
            </Button>
            <Button type="button" size="xs" disabled={isIdle} onClick={() => { void mark(true); }}>Mark as read</Button>
            <Button type="button" size="xs" disabled={isIdle} onClick={() => { void mark(false); }}>Mark as unread</Button>
            {isAdmin && <Button type="button" size="xs" disabled={isIdle} onClick={() => setOpen('collection')}>Add to collection…</Button>}
            {isAdmin && <Button type="button" size="xs" disabled={isIdle} onClick={() => setOpen('edit')}>Edit details…</Button>}
            <Button type="button" size="xs" variant="primary" className="ml-auto" disabled={isBusy} onClick={selection.stop}>Done</Button>
            {open === 'collection' && (
                <AddToCollectionModal
                    isOpen
                    onClose={() => setOpen(null)}
                    mediaId={chosen[0]?.id ?? ''}
                    addedWithIt={chosen.slice(1).map(title => title.id)}
                    libraryId={libraryId}
                    mediaType="Reading"
                    initialCollectionIds={NOTHING}
                    onSaved={() => undefined}
                    serverId={serverId}
                />
            )}
            {open === 'edit' && (
                <EditManyModal
                    kind={kind}
                    count={chosen.length}
                    onClose={() => setOpen(null)}
                    onApply={apply => {
                        setOpen(null);
                        void change(({ id }, index) => apply(id, index, serverId));
                    }}
                />
            )}
        </div>
    );
}
