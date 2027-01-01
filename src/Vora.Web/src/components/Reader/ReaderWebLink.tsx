import { Modal, ModalHeader } from '../Common/Modal';
import Button from '../Client/Primitives/Button';

export default function ReaderWebLink({ address, onClose }: { address: string; onClose: () => void }) {
    const open = () => {
        window.open(address, '_blank', 'noopener,noreferrer');
        onClose();
    };
    return (
        <Modal isOpen onClose={onClose} zIndex="z-[210]" label="Open this website?" closeOnBackdropClick>
            <ModalHeader title="Open this website?" onClose={onClose} />
            <div className="flex flex-col gap-2 p-5 text-sm">
                <p>This link leaves the book and opens in a new tab.</p>
                <p className="max-h-40 overflow-y-auto break-all text-[var(--vora-text-secondary)]">{address}</p>
            </div>
            <div className="flex justify-end gap-3 px-5 pb-5">
                <Button type="button" onClick={onClose}>Cancel</Button>
                <Button type="button" variant="primary" onClick={open}>Open</Button>
            </div>
        </Modal>
    );
}
