import { useCallback, useRef, useState, type ReactNode } from 'react';
import { useModalEscape } from '../../../hooks/useModalEscape';
import { useFocusTrap } from '../../../hooks/useModalFocus';
import Button from '../../Client/Primitives/Button';

interface NoticeState {
    isOpen: boolean;
    title: string;
    message: string;
    isError: boolean;
}

export type ShowNotice = (title: string, message: string, isError?: boolean) => void;

/**
 * The centred OK / error notice the settings tabs report a save or a failed test with.
 * Render `noticeModal` once at the end of the page and hand `showModal` to the tabs.
 */
export function useNoticeModal(): { noticeModal: ReactNode; showModal: ShowNotice } {
    const [notice, setNotice] = useState<NoticeState>({ isOpen: false, title: '', message: '', isError: false });

    const showModal = useCallback<ShowNotice>((title, message, isError = false) => {
        setNotice({ isOpen: true, title, message, isError });
    }, []);
    const closeModal = useCallback(() => setNotice(prev => ({ ...prev, isOpen: false })), []);
    const cardRef = useRef<HTMLDivElement>(null);
    useModalEscape(cardRef, notice.isOpen, closeModal);
    useFocusTrap(cardRef, notice.isOpen);

    const noticeModal = notice.isOpen && (
        <div className="vora-scrim fixed inset-0 z-[200] flex items-center justify-center backdrop-blur-sm p-4" onClick={closeModal}>
            <div ref={cardRef} role="dialog" aria-modal="true" aria-label={notice.title} className="vora-panel rounded-[var(--vora-shape-dialog)] bg-[var(--vora-bg-surface)] shadow-[var(--vora-shadow-overlay)] p-6 max-w-sm w-full text-center" onClick={e => e.stopPropagation()}>
                <div className={`w-14 h-14 rounded-full flex items-center justify-center mx-auto mb-4 ${notice.isError ? 'bg-[var(--vora-danger-soft)] text-[var(--vora-danger-text)]' : 'bg-[var(--vora-success-soft)] text-[var(--vora-success-text)]'}`}>
                    {notice.isError ? (
                        <svg className="w-7 h-7" fill="none" stroke="currentColor" viewBox="0 0 24 24"><path strokeLinecap="round" strokeLinejoin="round" strokeWidth={2} d="M6 18L18 6M6 6l12 12" /></svg>
                    ) : (
                        <svg className="w-7 h-7" fill="none" stroke="currentColor" viewBox="0 0 24 24"><path strokeLinecap="round" strokeLinejoin="round" strokeWidth={2} d="M5 13l4 4L19 7" /></svg>
                    )}
                </div>
                <h2 className="text-lg font-semibold text-[var(--vora-text-primary)] mb-2">{notice.title}</h2>
                <p className="text-sm text-[var(--vora-text-secondary)] mb-6 whitespace-pre-wrap">{notice.message}</p>
                <Button type="button" onClick={closeModal} variant="primary" className="w-full">OK</Button>
            </div>
        </div>
    );

    return { noticeModal, showModal };
}
