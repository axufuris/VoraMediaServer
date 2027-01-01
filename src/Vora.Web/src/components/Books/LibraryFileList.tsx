import { useState, type ReactNode } from 'react';
import Button from '../Client/Primitives/Button';
import { Modal, ModalBody, ModalHeader } from '../Common/Modal';

export interface ListedFile {
    key: string;
    path: string;
    detail: ReactNode;
}

interface LibraryFileListProps {
    title: string;
    note: string;
    help: string;
    files: ListedFile[];
}

export default function LibraryFileList({ title, note, help, files }: LibraryFileListProps) {
    const [open, setOpen] = useState(false);

    if (files.length === 0) return null;
    return (
        <>
            <div className="vora-panel mb-6 flex flex-wrap items-center justify-between gap-3 rounded-[var(--vora-shape-panel)] px-4 py-3 text-sm text-[var(--vora-text-secondary)]">
                <span>{note}</span>
                <Button type="button" size="sm" aria-label={`Show files: ${title}`} onClick={() => setOpen(true)}>Show files</Button>
            </div>
            <Modal isOpen={open} onClose={() => setOpen(false)} size="2xl" label={title} cardClassName="flex max-h-[85vh] flex-col">
                <ModalHeader title={title} onClose={() => setOpen(false)} />
                <ModalBody>
                    <p className="m-0 mb-4 text-sm text-[var(--vora-text-muted)]">{help}</p>
                    <ul className="m-0 list-none space-y-3 p-0">
                        {files.map(file => (
                            <li key={file.key} className="text-sm">
                                <span className="block break-all text-[var(--vora-text-primary)]">{file.path}</span>
                                <span className="block text-[var(--vora-text-muted)]">{file.detail}</span>
                            </li>
                        ))}
                    </ul>
                </ModalBody>
            </Modal>
        </>
    );
}
