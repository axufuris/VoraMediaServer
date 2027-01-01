import { useEffect, useRef, type ReactNode } from 'react';
import Button from '../Client/Primitives/Button';

interface ReaderEndingProps {
    onBack: () => void;
    onClose: () => void;
    children: ReactNode;
}

export default function ReaderEnding({ onBack, onClose, children }: ReaderEndingProps) {
    const back = useRef<HTMLButtonElement>(null);
    useEffect(() => { back.current?.focus({ preventScroll: true }); }, []);
    return (
        <div className="absolute inset-0 z-20 flex flex-col items-center overflow-y-auto bg-[var(--vora-bg-canvas)]">
            <div className="my-auto">
                {children}
                <div className="flex justify-center gap-3 pb-12">
                    <Button ref={back} type="button" onClick={onBack}>Back to the last page</Button>
                    <Button type="button" onClick={onClose}>Close</Button>
                </div>
            </div>
        </div>
    );
}
