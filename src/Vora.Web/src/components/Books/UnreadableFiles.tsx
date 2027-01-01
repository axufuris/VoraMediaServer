import { useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { bookService, type UnreadableFile } from '../../api/Books/bookService';
import Button from '../Client/Primitives/Button';
import { logPath } from '../Admin/logLinks';
import { Modal, ModalBody, ModalHeader } from '../Common/Modal';

interface UnreadableFilesProps {
    libraryId: string;
    serverId?: string;
    version: number;
}

export default function UnreadableFiles({ libraryId, serverId, version }: UnreadableFilesProps) {
    const [files, setFiles] = useState<UnreadableFile[]>([]);
    const [open, setOpen] = useState(false);

    useEffect(() => {
        let current = true;
        bookService.getUnreadableFiles(libraryId, serverId)
            .then(found => { if (current) setFiles(found); })
            .catch(error => console.error('Failed to load the files that could not be read', error));
        return () => { current = false; };
    }, [libraryId, serverId, version]);

    if (files.length === 0) return null;
    const title = files.length === 1 ? "1 file couldn't be read" : `${files.length.toLocaleString()} files couldn't be read`;
    return (
        <>
            <div className="vora-panel mb-6 flex flex-wrap items-center justify-between gap-3 rounded-[var(--vora-shape-panel)] px-4 py-3 text-sm text-[var(--vora-text-secondary)]">
                <span>{title}, so {files.length === 1 ? 'it is' : 'they are'} not in this library.</span>
                <Button type="button" size="sm" onClick={() => setOpen(true)}>Show files</Button>
            </div>
            <Modal isOpen={open} onClose={() => setOpen(false)} size="2xl" label={title} cardClassName="flex max-h-[85vh] flex-col">
                <ModalHeader title={title} onClose={() => setOpen(false)} />
                <ModalBody>
                <p className="m-0 mb-4 text-sm text-[var(--vora-text-muted)]">Vora tries a file again when it changes.</p>
                <ul className="m-0 list-none space-y-3 p-0">
                    {files.map(file => (
                        <li key={file.id} className="text-sm">
                            <span className="block break-all text-[var(--vora-text-primary)]">{file.filePath}</span>
                            <span className="block text-[var(--vora-text-muted)]">{file.reason} <Link to={logPath({ search: file.filePath.split(/[\\/]/).pop() ?? file.filePath }, serverId)} className="font-semibold text-[var(--vora-text-secondary)] underline">View log</Link></span>
                        </li>
                    ))}
                </ul>
                </ModalBody>
            </Modal>
        </>
    );
}
