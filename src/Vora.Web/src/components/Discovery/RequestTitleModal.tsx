import { useState } from 'react';
import { readingRequestService, type ReadingRequestOutcome, type ReadingRequestType, type RequestableTitle } from '../../api/Discovery/readingRequestService';
import { resolveReason } from '../../utils/apiError';
import { secureImageUrl } from '../../utils/secureImageUrl';
import { discoveryLibraryStatus } from '../../utils/discoveryLibraryStatus';
import Button from '../Client/Primitives/Button';
import { Modal, ModalBody, ModalFooter, ModalHeader } from '../Common/Modal';
import { READING_TYPE_NAMES } from './readingRequestText';

interface RequestTitleModalProps {
    title: RequestableTitle;
    type: ReadingRequestType;
    serverId?: string;
    onClose: () => void;
    onRequested: (outcome: ReadingRequestOutcome) => void;
    onOpenInLibrary: (mediaItemId: string) => void;
}

export default function RequestTitleModal({ title, type, serverId, onClose, onRequested, onOpenInLibrary }: RequestTitleModalProps) {
    const [isSending, setIsSending] = useState(false);
    const [failure, setFailure] = useState<string | null>(null);

    const name = READING_TYPE_NAMES[type.type].one;
    const other = type.type === 'EBook' ? 'audiobook' : 'e-book';
    const offersBoth = type.letsPersonChoose && title.hasBothFormats;
    const addsOther = !type.letsPersonChoose && type.startsOnBoth && title.hasBothFormats;
    const hasItsOwnPage = type.type === 'Audiobook';
    const isRequested = discoveryLibraryStatus(false, title.requestStatus) === 'requested';
    const facts = [title.author, title.publisher, title.year, title.issueCount ? `${title.issueCount} issue${title.issueCount === 1 ? '' : 's'}` : null].filter(Boolean).join(' · ');

    const send = async (bothFormats: boolean) => {
        setIsSending(true);
        setFailure(null);
        try {
            onRequested(await readingRequestService.request(type.type, title, bothFormats, serverId));
        } catch (error) {
            setFailure(resolveReason(error) ?? 'The request wasn’t made. Try again in a moment.');
            setIsSending(false);
        }
    };

    const bothButton = offersBoth && (
        <Button key="both" type="button" variant={type.startsOnBoth ? 'primary' : 'secondary'} disabled={isSending} onClick={() => send(true)}>Request both formats</Button>
    );
    const oneButton = (
        <Button key="one" type="button" variant={offersBoth && type.startsOnBoth ? 'secondary' : 'primary'} disabled={isSending} onClick={() => send(false)}>{`Request ${name}`}</Button>
    );

    return (
        <Modal isOpen onClose={onClose} size="2xl" label={title.title}>
            <ModalHeader title={title.title} subtitle={facts} onClose={onClose} />
            <ModalBody>
                <div className="flex gap-5 max-md:flex-col">
                    {title.coverUrl && (
                        <img src={secureImageUrl(title.coverUrl, 'poster')} alt="" className="w-36 shrink-0 self-start rounded-[var(--vora-shape-card)]" />
                    )}
                    <div className="min-w-0 space-y-3 text-sm" style={{ color: 'var(--vora-text-secondary)' }}>
                        <p className="m-0 whitespace-pre-line">{title.description || 'No description.'}</p>
                        {addsOther && !isRequested && !title.mediaItemId && <p className="m-0" style={{ color: 'var(--vora-text-muted)' }}>{`The ${other} is asked for too.`}</p>}
                        {failure && <p role="alert" className="m-0" style={{ color: 'var(--vora-danger-text)' }}>{failure}</p>}
                    </div>
                </div>
            </ModalBody>
            <ModalFooter>
                <div className="flex flex-wrap items-center justify-end gap-3">
                    {title.mediaItemId ? hasItsOwnPage ? (
                        <Button type="button" variant="primary" onClick={() => title.mediaItemId && onOpenInLibrary(title.mediaItemId)}>Open in the library</Button>
                    ) : (
                        <p className="m-0 text-sm" style={{ color: 'var(--vora-text-secondary)' }}>In your library.</p>
                    ) : isRequested ? (
                        <p className="m-0 text-sm" style={{ color: 'var(--vora-text-secondary)' }}>
                            {title.requestStatus === 'Pending' ? 'Requested, waiting for an administrator.' : 'Already requested.'}
                        </p>
                    ) : type.startsOnBoth ? [oneButton, bothButton] : [bothButton, oneButton]}
                </div>
            </ModalFooter>
        </Modal>
    );
}
