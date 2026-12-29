import { useCallback, useEffect, useMemo, useRef, useState, useSyncExternalStore } from 'react';
import type { ReactNode } from 'react';
import { createPortal } from 'react-dom';
import { DialogContext, type AlertOptions, type ConfirmOptions, type PromptOptions, type DialogApi } from './useDialog';
import { keepTabInside } from '../utils/focusTrap';
import { returnFocusTo } from '../hooks/useModalFocus';

type DialogState = { id: number } & (
    | { kind: 'alert'; options: AlertOptions; resolve: () => void }
    | { kind: 'confirm'; options: ConfirmOptions; resolve: (value: boolean) => void }
    | { kind: 'prompt'; options: PromptOptions; resolve: (value: string | null) => void });

interface FocusHandoff {
    id: number;
    root: Element | null;
    opener: Element | null;
}

let lastDialogId = 0;
const nextDialogId = () => ++lastDialogId;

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
            const id = nextDialogId();
            setStack((s) => [...s, { id, kind: 'alert', options: normalizeAlert(input), resolve }]);
        }),
        confirm: (input) => new Promise<boolean>((resolve) => {
            const id = nextDialogId();
            setStack((s) => [...s, { id, kind: 'confirm', options: normalizeConfirm(input), resolve }]);
        }),
        prompt: (input) => new Promise<string | null>((resolve) => {
            const id = nextDialogId();
            setStack((s) => [...s, { id, kind: 'prompt', options: normalizePrompt(input), resolve }]);
        })
    }), []);

    const handoffRef = useRef<FocusHandoff | null>(null);
    const closeTop = useCallback((handoff: FocusHandoff) => {
        handoffRef.current = handoff;
        setStack((s) => s.slice(0, -1));
    }, []);
    const openerFor = useCallback((focused: Element | null) => {
        const handoff = handoffRef.current;
        if (!handoff) return focused;
        const strayed = focused === null || focused === document.body || !focused.isConnected || handoff.root?.contains(focused) === true;
        return strayed ? handoff.opener : focused;
    }, []);
    const settleHandoff = useCallback((id: number) => {
        if (handoffRef.current?.id === id) handoffRef.current = null;
    }, []);
    const fullscreen = useSyncExternalStore(subscribeToFullscreen, fullscreenElement, noFullscreenElement);

    return (
        <DialogContext.Provider value={api}>
            {children}
            {stack.length > 0 && createPortal(
                stack.map((dialog, idx) => (
                    <DialogShell
                        key={dialog.id}
                        dialog={dialog}
                        onClose={closeTop}
                        openerFor={openerFor}
                        settleHandoff={settleHandoff}
                        isTop={idx === stack.length - 1}
                    />
                )),
                fullscreen ?? document.body
            )}
        </DialogContext.Provider>
    );
}

interface DialogShellProps {
    dialog: DialogState;
    onClose: (handoff: FocusHandoff) => void;
    openerFor: (focused: Element | null) => Element | null;
    settleHandoff: (id: number) => void;
    isTop: boolean;
}

function DialogShell({ dialog, onClose, openerFor, settleHandoff, isTop }: DialogShellProps) {
    const rootRef = useRef<HTMLDivElement>(null);
    const inputRef = useRef<HTMLInputElement | HTMLTextAreaElement>(null);
    const confirmButtonRef = useRef<HTMLButtonElement>(null);
    const cancelButtonRef = useRef<HTMLButtonElement>(null);
    const [opener] = useState(() => openerFor(document.activeElement));
    const [promptValue, setPromptValue] = useState(
        dialog.kind === 'prompt' ? (dialog.options.defaultValue ?? '') : ''
    );

    const tone = dialog.options.tone ?? 'default';
    const startsOnCancel = tone === 'danger' && dialog.kind !== 'alert';
    const confirmClass =
        tone === 'danger' ? 'bg-[var(--vora-danger-500)] hover:bg-[var(--vora-danger-text)]'
            : tone === 'success' ? 'bg-[var(--vora-success-500)] hover:bg-[var(--vora-success-text)]'
                : 'bg-[var(--vora-accent-500)] hover:bg-[var(--vora-accent-hover)]';

    const handleCancel = useCallback(() => {
        if (dialog.kind === 'confirm') dialog.resolve(false);
        else if (dialog.kind === 'prompt') dialog.resolve(null);
        else dialog.resolve();
        onClose({ id: dialog.id, root: rootRef.current, opener });
    }, [dialog, onClose, opener]);

    const handleConfirm = useCallback(() => {
        if (dialog.kind === 'confirm') dialog.resolve(true);
        else if (dialog.kind === 'prompt') dialog.resolve(promptValue);
        else dialog.resolve();
        onClose({ id: dialog.id, root: rootRef.current, opener });
    }, [dialog, promptValue, onClose, opener]);

    const enterConfirms = useCallback((target: EventTarget | null) => {
        const root = rootRef.current;
        if (target === confirmButtonRef.current) return true;
        if (target === inputRef.current) return target instanceof HTMLInputElement;
        if (startsOnCancel) return false;
        if (!(target instanceof Element) || target === document.body) return true;
        if (!root || !root.contains(target)) return false;
        const interactive = target.closest(interactiveSelector);
        return interactive === null || interactive === root || !root.contains(interactive);
    }, [startsOnCancel]);

    useEffect(() => {
        if (!isTop) return;
        const handler = (e: KeyboardEvent) => {
            if (e.isComposing) return;
            if (e.key === 'Escape') {
                e.preventDefault();
                handleCancel();
            } else if (e.key === 'Tab') {
                if (rootRef.current) keepTabInside(rootRef.current, e);
            } else if (e.key === 'Enter') {
                const target = e.target;
                const inside = target instanceof Element && rootRef.current?.contains(target) === true;
                if (e.repeat) {
                    e.preventDefault();
                } else if (enterConfirms(target)) {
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
        returnFocusTo(opener);
        settleHandoff(dialog.id);
    }, [opener, settleHandoff, dialog.id]);

    useEffect(() => {
        if (!isTop) return;
        if (dialog.kind === 'prompt') {
            inputRef.current?.focus();
            inputRef.current?.select();
        } else if (startsOnCancel) {
            cancelButtonRef.current?.focus();
        } else {
            confirmButtonRef.current?.focus();
        }
    }, [isTop, dialog.kind, startsOnCancel]);

    return (
        <div
            ref={rootRef}
            role="dialog"
            aria-modal="true"
            aria-label={dialog.options.title ?? 'Dialog'}
            tabIndex={-1}
            data-vora-over-player=""
            data-vora-portal=""
            className="fixed inset-0 z-[100001] flex items-center justify-center bg-[var(--vora-bg-overlay)] p-4 focus-visible:outline-none!"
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
                            ref={cancelButtonRef}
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
