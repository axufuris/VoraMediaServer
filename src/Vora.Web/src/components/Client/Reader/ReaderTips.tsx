import { Modal, ModalHeader } from '../../Common/Modal';
import Button from '../Primitives/Button';

const KEYS: [string, string][] = [
    ['← → Page Up, Page Down or Space', 'Turn the page'],
    ['Click or tap the edge of the page', 'Turn the page'],
    ['Click or tap the middle, or Esc', 'Show or hide the controls'],
    ['Ctrl + F', 'Search this book'],
    ['F', 'Full screen'],
];

export default function ReaderTips({ canReadAlong, onClose }: { canReadAlong: boolean; onClose: () => void }) {
    const rows: [string, string][] = canReadAlong ? [...KEYS, ['Shift + Space', 'Play or pause read-along']] : KEYS;
    return (
        <Modal isOpen onClose={onClose} zIndex="z-[210]" label="Reading tips" closeOnBackdropClick>
            <ModalHeader title="Reading tips" onClose={onClose} />
            <dl className="flex flex-col gap-3 p-5 text-sm">
                {rows.map(([keys, does]) => (
                    <div key={keys} className="flex justify-between gap-6">
                        <dt className="text-[var(--vora-text-secondary)]">{keys}</dt>
                        <dd className="shrink-0 text-right">{does}</dd>
                    </div>
                ))}
            </dl>
            <div className="flex justify-end px-5 pb-5"><Button type="button" variant="primary" onClick={onClose}>Got it</Button></div>
        </Modal>
    );
}
