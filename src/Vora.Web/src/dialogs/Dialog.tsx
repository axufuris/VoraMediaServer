import { useCallback, useEffect, useMemo, useRef, useState, useSyncExternalStore } from 'react';
import type { ReactNode } from 'react';
import { createPortal } from 'react-dom';
import { DialogContext, type AlertOptions, type ConfirmOptions, type PromptOptions, type DialogApi } from './useDialog';

type DialogState =
    | { kind: 'alert'; options: AlertOptions; resolve: () => void }
    | { kind: 'confirm'; options: ConfirmOptions; resolve: (value: boolean) => void }
    | { kind: 'prompt'; options: PromptOptions; resolve: (value: string | null) => void };

const normalizeAlert = (input: AlertOptions | string): AlertOptions =>
    typeof input === 'string' ? { message: input } : input;

const normalizeConfirm = (input: ConfirmOptions | string): ConfirmOptions =>
    typeof input === 'string' ? { message: input } : input;

const normalizePrompt = (input: PromptOptions | string): PromptOptions =>
    typeof input === 'string' ? { message: input } : input;

const subscribeToFullscreen = (onChange: () => void) => {
    document.addEventListener('fullscreenchange', onChange);
    return () => document.removeEventListener('fullscreenchange', onChange);
};

const fullscreenElement = (): Element | null => document.fullscreenElement;

const noFullscreenElement = (): Element | null => null;

const interactiveSelector = 'a[href], button, input, select, textarea, summary, [contenteditable]:not([contenteditable="false"]), [tabindex]';

export function DialogProvider({ children }: { children: ReactNode }) {
    const [stack, setStack] = useState<DialogState[]>([]);

    const api = useMemo<DialogApi>(() => ({
        alert: (input) => new Promise<void>((resolve) => {
            setStack((s) => [...s, { kind: 'alert', options: normalizeAlert(input), resolve }]);
        }),
        confirm: (input) => new Promise<boolean>((resolve) => {
            setStack((s) => [...s, { kind: 'confirm', options: normalizeConfirm(input), resolve }]);
        }),
        prompt: (input) => new Promise<string | null>((resolve) => {
            setStack((s) => [...s, { kind: 'prompt', options: normalizePrompt(input), resolve }]);
        })
    }), []);

    const closeTop = useCallback(() => setStack((s) => s.slice(0, -1)), []);
    const fullscreen = useSyncExternalStore(subscribeToFullscreen, fullscreenElement, noFullscreenElement);

    return (
        <DialogContext.Provider value={api}>
            {children}
            {stack.length > 0 && createPortal(
                stack.map((dialog, idx) => (
                    <DialogShell key={idx} dialog={dialog} onClose={closeTop} isTop={idx === stack.length - 1} />
                )),
                fullscreen ?? document.body
            )}
        </DialogContext.Provider>
    );
}

interface DialogShellProps {
    dialog: DialogState;
    onClose: () => void;
    isTop: boolean;
}

function DialogShell({ dialog, onClose, isTop }: DialogShellProps) {
    const rootRef = useRef<HTMLDivElement>(null);
    const inputRef = useRef<HTMLInputElement | HTMLTextAreaElement>(null);
    const confirmButtonRef = useRef<HTMLButtonElement>(null);
    const [opener] = useState(() => document.activeElement);
    const [promptValue, setPromptValue] = useState(
        dialog.kind === 'prompt' ? (dialog.options.defaultValue ?? '') : ''
    );

    const tone = dialog.options.tone ?? 'default';
    const confirmClass =
        tone === 'danger' ? 'bg-[var(--vora-danger-500)] hover:bg-[var(--vora-danger-text)]'
            : tone === 'success' ? 'bg-[var(--vora-success-500)] hover:bg-[var(--vora-success-text)]'
                : 'bg-[var(--vora-accent-500)] hover:bg-[var(--vora-accent-hover)]';

    const handleCancel = useCallback(() => {
        if (dialog.kind === 'confirm') dialog.resolve(false);
        else if (dialog.kind === 'prompt') dialog.resolve(null);
        else dialog.resolve();
        onClose();
    }, [dialog, onClose]);

    const handleConfirm = useCallback(() => {
        if (dialog.kind === 'confirm') dialog.resolve(true);
        else if (dialog.kind === 'prompt') dialog.resolve(promptValue);
        else dialog.resolve();
        onClose();
    }, [dialog, promptValue, onClose]);

    const enterConfirms = useCallback((target: EventTarget | null) => {
        const root = rootRef.current;
        if (!(target instanceof Element) || target === document.body) return true;
        if (!root || !root.contains(target)) return false;
        if (target === confirmButtonRef.current) return true;
        if (target === inputRef.current) return target instanceof HTMLInputElement;
        const interactive = target.closest(interactiveSelector);
        return interactive === null || !root.contains(interactive);
    }, []);

    useEffect(() => {
        if (!isTop) return;
        const handler = (e: KeyboardEvent) => {
            if (e.key === 'Escape') {
                e.preventDefault();
                handleCancel();
            } else if (e.key === 'Enter') {
                const target = e.target;
                const inside = target instanceof Element && rootRef.current?.contains(target) === true;
                if (enterConfirms(target)) {
                    e.preventDefault();
                    handleConfirm();
                } else if (!inside) {
                    e.preventDefault();
                }
            }
        };
        window.addEventListener('keydown', handler, true);
        return () => window.removeEventListener('keydown', handler, true);
    }, [isTop, handleCancel, handleConfirm, enterConfirms]);

    useEffect(() => () => {
        const focused = document.activeElement;
        if (focused !== null && focused !== document.body) return;
        if (opener instanceof HTMLElement && opener !== document.body && opener.isConnected) opener.focus({ preventScroll: true });
    }, [opener]);

    useEffect(() => {
        if (!isTop) return;
        if (dialog.kind === 'prompt') {
            inputRef.current?.focus();
            inputRef.current?.select();
        } else {
            confirmButtonRef.current?.focus();
        }
    }, [isTop, dialog.kind]);

    return (
        <div
            ref={rootRef}
            role="dialog"
            aria-modal="true"
            aria-label={dialog.options.title ?? 'Dialog'}
            data-vora-over-player=""
            data-vora-portal=""
            className="fixed inset-0 z-[100001] flex items-center justify-center bg-[var(--vora-bg-overlay)] p-4"
            onClick={(e) => { if (e.target === e.currentTarget) handleCancel(); }}
        >
            <div className="bg-[var(--vora-bg-raised)] border border-[var(--vora-border-subtle)] rounded-lg shadow-[var(--vora-shadow-overlay)] max-w-md w-full p-6">
                {dialog.options.title && (
                    <h2 className="text-lg font-semibold text-[var(--vora-text-primary)] mb-2">{dialog.options.title}</h2>
                )}
                <p className="text-[var(--vora-text-secondary)] whitespace-pre-line">{dialog.options.message}</p>

                {dialog.kind === 'prompt' && (
                    dialog.options.multiline ? (
                        <textarea
                            ref={inputRef as React.RefObject<HTMLTextAreaElement>}
                            value={promptValue}
                            onChange={(e) => setPromptValue(e.target.value)}
                            placeholder={dialog.options.placeholder}
                            rows={4}
                            className="mt-4 w-full bg-[var(--vora-bg-sunken)] border border-[var(--vora-border-subtle)] rounded px-3 py-2 text-[var(--vora-text-primary)] focus:outline-none focus:border-[var(--vora-accent-500)]"
                        />
                    ) : (
                        <input
                            ref={inputRef as React.RefObject<HTMLInputElement>}
                            type="text"
                            value={promptValue}
                            onChange={(e) => setPromptValue(e.target.value)}
                            placeholder={dialog.options.placeholder}
                            className="mt-4 w-full bg-[var(--vora-bg-sunken)] border border-[var(--vora-border-subtle)] rounded px-3 py-2 text-[var(--vora-text-primary)] focus:outline-none focus:border-[var(--vora-accent-500)]"
                        />
                    )
                )}

                <div className="mt-6 flex justify-end gap-2">
                    {dialog.kind !== 'alert' && (
                        <button
                            type="button"
                            onClick={handleCancel}
                            className="vora-focus-fill px-4 py-2 rounded text-[var(--vora-text-secondary)] hover:bg-[var(--vora-bg-sunken)]"
                        >
                            {dialog.options.cancelText ?? 'Cancel'}
                        </button>
                    )}
                    <button
                        ref={confirmButtonRef}
                        type="button"
                        onClick={handleConfirm}
                        data-filled="true"
                        data-tone={tone === 'default' ? undefined : tone}
                        className={`vora-focus-fill px-4 py-2 rounded text-[var(--vora-accent-contrast)] ${confirmClass}`}
                    >
                        {dialog.options.confirmText ?? (dialog.kind === 'alert' ? 'OK' : 'Confirm')}
                    </button>
                </div>
            </div>
        </div>
    );
}
