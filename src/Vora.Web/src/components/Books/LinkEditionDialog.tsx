import { useEffect, useState } from 'react';
import { bookService, type BookDetails, type BookListItem } from '../../api/Books/bookService';
import { readAlongService } from '../../api/Books/readAlongService';
import { errorDetail } from '../../utils/apiError';
import { isEbook } from '../../utils/bookProgress';
import { Modal, ModalHeader } from '../Common/Modal';
import Button from '../Client/Primitives/Button';
import { TextField } from '../Client/Primitives/Field';

const SHOWN = 20;
const TYPING_PAUSE_MS = 250;

interface LinkEditionDialogProps {
    book: BookDetails;
    serverId?: string;
    onLinked: () => void;
    onClose: () => void;
}

export default function LinkEditionDialog({ book, serverId, onLinked, onClose }: LinkEditionDialogProps) {
    const [search, setSearch] = useState(book.title);
    const [found, setFound] = useState<BookListItem[] | null>(null);
    const [problem, setProblem] = useState<string | null>(null);
    const [saving, setSaving] = useState(false);
    const wanted = isEbook(book) ? 'Audiobook' : 'EBook';
    const wantedLabel = isEbook(book) ? 'audiobook' : 'e-book';

    useEffect(() => {
        let current = true;
        const timer = setTimeout(() => {
            bookService.getBooks({ format: wanted, search: search.trim() || undefined, take: SHOWN }, serverId)
                .then(page => { if (current) { setFound(page.items); setProblem(null); } })
                .catch(error => { if (current) setProblem(errorDetail(error, "Couldn't search the books")); });
        }, TYPING_PAUSE_MS);
        return () => { current = false; clearTimeout(timer); };
    }, [search, serverId, wanted]);

    const link = async (otherId: string) => {
        setSaving(true);
        try {
            await readAlongService.link(book.id, otherId, serverId);
            onLinked();
            onClose();
        } catch (error) {
            setProblem(errorDetail(error, "Couldn't link these books"));
            setSaving(false);
        }
    };

    return (
        <Modal isOpen onClose={onClose} size="md" zIndex="z-[200]" cardClassName="p-6">
            <ModalHeader title={`Link an ${wantedLabel}`} onClose={onClose} bordered={false} />
            <p className="mb-3 text-sm text-[var(--vora-text-secondary)]">Pick the {wantedLabel} of {book.title}. Linked editions show up on each other&apos;s page and can be used for read-along.</p>
            <TextField aria-label={`Search ${wantedLabel}s`} value={search} onChange={event => setSearch(event.target.value)} autoFocus />
            {problem && <p role="alert" className="mt-3 text-sm text-[var(--vora-danger-text)]">{problem}</p>}
            <ul className="m-0 mt-3 max-h-80 list-none space-y-2 overflow-y-auto p-0">
                {found?.map(item => (
                    <li key={item.id} className="flex items-center justify-between gap-4 rounded-md border border-[var(--vora-border-subtle)] bg-[var(--vora-bg-sunken)] p-3">
                        <span className="min-w-0 text-sm">
                            <span className="block truncate font-medium text-[var(--vora-text-primary)]">{item.title}</span>
                            <span className="block truncate text-xs text-[var(--vora-text-muted)]">{[item.authors, item.narrators && `Narrated by ${item.narrators}`].filter(Boolean).join(' · ')}</span>
                        </span>
                        <Button type="button" size="sm" disabled={saving} aria-label={`Link ${item.title}`} onClick={() => { void link(item.id); }}>Link</Button>
                    </li>
                ))}
            </ul>
            {found?.length === 0 && <p className="mt-3 text-sm text-[var(--vora-text-muted)]">No {wantedLabel} found.</p>}
        </Modal>
    );
}
