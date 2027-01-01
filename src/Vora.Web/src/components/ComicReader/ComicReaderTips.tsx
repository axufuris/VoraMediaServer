import Button from '../Client/Primitives/Button';
import { Modal, ModalHeader } from '../Common/Modal';

const PAGE_TIPS: [string, string][] = [
    ['← → Page Up, Page Down or Space', 'Turn the page'],
    ['Click or tap the edge, or swipe', 'Turn the page'],
    ['Click or tap the middle', 'Show or hide the controls'],
    ['Mouse wheel, + and −, or pinch', 'Zoom'],
    ['Double-tap the middle', 'Zoom in or out'],
];
const WEBTOON_TIPS: [string, string][] = [
    ['Page Up, Page Down or Space', 'Scroll'],
    ['← →', 'Previous or next page'],
    ['Click or tap', 'Show or hide the controls'],
    ['Ctrl + mouse wheel, + and −, or pinch', 'Zoom'],
    ['Double-tap', 'Zoom in or out'],
];
const KEY_TIPS: [string, string][] = [
    ['F', 'Full screen'],
    ['Esc', 'Close the comic'],
];

export default function ComicReaderTips({ scrolls, onClose }: { scrolls: boolean; onClose: () => void }) {
    return (
        <Modal isOpen onClose={onClose} zIndex="z-[210]" label="Reading tips" closeOnBackdropClick>
            <ModalHeader title="Reading tips" onClose={onClose} />
            <dl className="flex flex-col gap-3 overflow-y-auto p-5 text-sm">
                {[...(scrolls ? WEBTOON_TIPS : PAGE_TIPS), ...KEY_TIPS].map(([keys, does]) => (
                    <div key={keys} className="flex justify-between gap-6">
                        <dt className="text-[var(--vora-text-secondary)]">{keys}</dt>
                        <dd className="text-right">{does}</dd>
                    </div>
                ))}
            </dl>
            <div className="flex justify-end px-5 pb-5"><Button type="button" variant="primary" onClick={onClose}>Got it</Button></div>
        </Modal>
    );
}
