import { useRef, type ReactNode } from 'react';
import { useModalEscape } from '../../hooks/useModalEscape';
import { useFocusTrap } from '../../hooks/useModalFocus';
import CloseButton from '../Client/Primitives/CloseButton';

interface ReaderPanelProps {
    title: string;
    onClose: () => void;
    children: ReactNode;
}

export default function ReaderPanel({ title, onClose, children }: ReaderPanelProps) {
    const cardRef = useRef<HTMLElement>(null);
    useModalEscape(cardRef, true, onClose);
    useFocusTrap(cardRef, true);

    return (
        <div className="absolute inset-0 z-20" onClick={onClose}>
            <section
                ref={cardRef}
                role="dialog"
                aria-modal="true"
                aria-label={title}
                onClick={event => event.stopPropagation()}
                className="vora-panel absolute right-4 top-16 flex max-h-[calc(100%-5rem)] w-[24rem] flex-col rounded-[var(--vora-shape-dialog)] text-[var(--vora-text-primary)] focus-visible:outline-none! max-md:inset-x-0 max-md:bottom-0 max-md:top-auto max-md:max-h-[75%] max-md:w-full max-md:rounded-b-none max-md:pb-[env(safe-area-inset-bottom)]"
            >
                <header className="flex items-center justify-between px-5 pb-2 pt-4">
                    <h2 className="text-base font-semibold">{title}</h2>
                    <CloseButton type="button" onClick={onClose} />
                </header>
                {children}
            </section>
        </div>
    );
}
