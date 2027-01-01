import { useEffect, useState, type FormEvent } from 'react';
import { bookDownloadService, type BookDownloadFile, type BookDownloads } from '../../api/Books/bookDownloadService';
import { errorDetail } from '../../utils/apiError';
import { formatBytes } from '../../utils/formatBytes';
import { Modal, ModalHeader } from '../Common/Modal';
import Button from '../Client/Primitives/Button';
import { TextField } from '../Client/Primitives/Field';

interface BookDownloadDialogProps {
    itemId: string;
    title: string;
    serverId?: string;
    onClose: () => void;
}

export default function BookDownloadDialog({ itemId, title, serverId, onClose }: BookDownloadDialogProps) {
    const [downloads, setDownloads] = useState<BookDownloads | null>(null);
    const [problem, setProblem] = useState<string | null>(null);
    const [done, setDone] = useState<string | null>(null);
    const [working, setWorking] = useState<string | null>(null);

    useEffect(() => {
        let current = true;
        bookDownloadService.get(itemId, serverId)
            .then(found => { if (current) setDownloads(found); })
            .catch(error => { if (current) setProblem(errorDetail(error, "Couldn't list the files")); });
        return () => { current = false; };
    }, [itemId, serverId]);

    const attempt = async (key: string, failed: string, work: () => Promise<string | null>) => {
        setWorking(key);
        setProblem(null);
        setDone(null);
        try {
            setDone(await work());
        } catch (error) {
            setProblem(errorDetail(error, failed));
        } finally {
            setWorking(null);
        }
    };

    const download = (file: BookDownloadFile, asEpub: boolean) => attempt(`${file.id}-${asEpub ? 'epub' : 'file'}`, "Couldn't download the file", async () => {
        const link = document.createElement('a');
        link.href = await bookDownloadService.getUrl(itemId, file.id, asEpub, serverId);
        link.download = '';
        document.body.appendChild(link);
        link.click();
        link.remove();
        return 'The download has started.';
    });

    const send = (file: BookDownloadFile, address: string) => attempt(`${file.id}-send`, "Couldn't send the book", async () => {
        await bookDownloadService.send(itemId, file.id, serverId);
        return `Sent to ${address}. It can take a few minutes to arrive.`;
    });

    const saveAddress = (address: string | null) => attempt('address', "Couldn't save the address", async () => {
        const eReader = await bookDownloadService.saveEReader(address, serverId);
        setDownloads(current => current && { ...current, eReader });
        return eReader.address ? 'Address saved.' : 'Address removed.';
    });

    const eReader = downloads?.eReader;
    const sendable = downloads?.files.some(file => file.canSend) ?? false;

    return (
        <Modal isOpen onClose={onClose} size="md" zIndex="z-[200]" cardClassName="p-6">
            <ModalHeader title={`Download ${title}`} onClose={onClose} bordered={false} />
            {!downloads && !problem && <p className="text-sm text-[var(--vora-text-muted)]">Loading…</p>}
            {downloads?.files.length === 0 && <p className="text-sm text-[var(--vora-text-muted)]">There is no file to download.</p>}
            {downloads && downloads.files.length > 0 && (
                <ul aria-label="Files" className="m-0 list-none space-y-2 p-0">
                    {downloads.files.map(file => {
                        const name = file.format.toUpperCase();
                        const address = eReader?.isEmailReady && file.canSend ? eReader.address : null;
                        return (
                            <li key={file.id} className="flex flex-wrap items-center justify-between gap-3 rounded-md border border-[var(--vora-border-subtle)] bg-[var(--vora-bg-sunken)] p-3">
                                <span className="text-sm">
                                    <span className="font-medium text-[var(--vora-text-primary)]">{name}</span>
                                    <span className="ml-2 text-[var(--vora-text-muted)]">{formatBytes(file.sizeBytes)}</span>
                                </span>
                                <span className="flex flex-wrap gap-2">
                                    <Button type="button" size="sm" disabled={working !== null} onClick={() => { void download(file, false); }}>Download {name}</Button>
                                    {file.hasEpubCopy && <Button type="button" size="sm" disabled={working !== null} onClick={() => { void download(file, true); }}>{working === `${file.id}-epub` ? 'Preparing…' : 'Download as EPUB'}</Button>}
                                    {address && <Button type="button" size="sm" disabled={working !== null} onClick={() => { void send(file, address); }}>{working === `${file.id}-send` ? 'Sending…' : 'Send to e-reader'}</Button>}
                                </span>
                            </li>
                        );
                    })}
                </ul>
            )}
            {problem && <p role="alert" className="mb-0 mt-3 text-sm text-[var(--vora-danger-text)]">{problem}</p>}
            {done && <p role="status" className="mb-0 mt-3 text-sm text-[var(--vora-text-secondary)]">{done}</p>}
            {eReader?.isEmailReady && sendable && (
                <EReaderAddress key={eReader.address} saved={eReader.address} sentFrom={eReader.sentFrom} disabled={working !== null} onSave={address => { void saveAddress(address); }} />
            )}
        </Modal>
    );
}

function EReaderAddress({ saved, sentFrom, disabled, onSave }: { saved: string | null; sentFrom: string | null; disabled: boolean; onSave: (address: string | null) => void }) {
    const [address, setAddress] = useState(saved ?? '');
    const wanted = address.trim();

    const submit = (event: FormEvent) => {
        event.preventDefault();
        if (!disabled && wanted !== (saved ?? '')) onSave(wanted || null);
    };

    return (
        <form onSubmit={submit} className="mt-6">
            <label htmlFor="e-reader-address" className="mb-1 block text-sm font-medium text-[var(--vora-text-secondary)]">Your e-reader&apos;s email address</label>
            <div className="flex items-center gap-2">
                <TextField id="e-reader-address" type="email" value={address} placeholder="name@kindle.com" autoComplete="off" className="min-w-0 flex-1" onChange={event => setAddress(event.target.value)} />
                <Button type="submit" size="sm" disabled={disabled || wanted === (saved ?? '')}>Save</Button>
            </div>
            <p className="mb-0 mt-2 text-xs text-[var(--vora-text-muted)]">
                Books are sent from {sentFrom}. A Kindle only takes email from addresses on its approved list, so add this one in your Amazon account under Personal Document Settings.
            </p>
        </form>
    );
}
