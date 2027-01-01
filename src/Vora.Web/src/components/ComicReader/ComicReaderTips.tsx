import Button from '../Client/Primitives/Button';
import { Modal, ModalHeader } from '../Common/Modal';
import type { ReadingKind } from './comicPages';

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
const GUIDED_TIPS: [string, string][] = [
    ['← → Page Up, Page Down or Space', 'Next or previous panel'],
    ['Click or tap the edge, or swipe', 'Next or previous panel'],
    ['Click or tap the middle', 'Show or hide the controls'],
];
const GUIDED_KEY_TIP: [string, string] = ['G', 'Guided View on or off'];
const READ_ALOUD_TIP: [string, string] = ['R', 'Read aloud on or off'];
const BOOKMARK_TIP: [string, string] = ['B', 'Bookmark this page'];
const FULL_SCREEN_TIP: [string, string] = ['F', 'Full screen'];

export default function ComicReaderTips({ scrolls, guided, canReadAloud, canBookmark, kind, onClose }: { scrolls: boolean; guided?: boolean; canReadAloud: boolean; canBookmark: boolean; kind: ReadingKind; onClose: () => void }) {
    return (
        <Modal isOpen onClose={onClose} zIndex="z-[210]" label="Reading tips" closeOnBackdropClick>
            <ModalHeader title="Reading tips" onClose={onClose} />
            <dl className="flex flex-col gap-3 overflow-y-auto p-5 text-sm">
                {[...(scrolls ? WEBTOON_TIPS : guided ? GUIDED_TIPS : PAGE_TIPS), ...(scrolls || guided === undefined ? [] : [GUIDED_KEY_TIP]), ...(canReadAloud ? [READ_ALOUD_TIP] : []), ...(canBookmark ? [BOOKMARK_TIP] : []), FULL_SCREEN_TIP, ['Esc', `Close the ${kind}`]].map(([keys, does]) => (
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
