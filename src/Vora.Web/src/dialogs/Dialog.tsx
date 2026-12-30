import { useCallback, useEffect, useLayoutEffect, useMemo, useRef, useState, useSyncExternalStore } from 'react';
import type { ReactNode } from 'react';
import { createPortal } from 'react-dom';
import { DialogContext, type AlertOptions, type ConfirmOptions, type PromptOptions, type DialogApi } from './useDialog';
import { keepFocusInside, keepTabInside } from '../utils/focusTrap';
import { focusOriginOf, returnFocusTo, type FocusOrigin } from '../hooks/useModalFocus';

type DialogState = { id: number; origin: FocusOrigin } & (
    | { kind: 'alert'; options: AlertOptions; resolve: () => void }
    | { kind: 'confirm'; options: ConfirmOptions; resolve: (value: boolean) => void }
    | { kind: 'prompt'; options: PromptOptions; resolve: (value: string | null) => void });

interface FocusHandoff {
    id: number;
    root: Element | null;
    origin: FocusOrigin;
}

const imeProcessingKeyCode = 229;

const isComposing = (e: KeyboardEvent): boolean => e.isComposing || e.keyCode === imeProcessingKeyCode;

const showsOnlyItself = (element: Element | null): boolean =>
    element instanceof HTMLIFrameElement || element instanceof HTMLVideoElement;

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

const holdLapsesAfterMs = 1000;

interface KeyPress {
    event: KeyboardEvent;
    at: number;
    continuesHold: boolean;
}

type KeyPresses = Map<string, KeyPress>;

function pressOf(presses: KeyPresses, event: KeyboardEvent): KeyPress {
    const last = presses.get(event.key);
    if (last?.event === event) return last;
    const at = Date.now();
    const press = { event, at, continuesHold: last !== undefined && at - last.at < holdLapsesAfterMs };
    presses.set(event.key, press);
    return press;
}

function isHeld(presses: KeyPresses, key: string): boolean {
    const last = presses.get(key);
    return last !== undefined && Date.now() - last.at < holdLapsesAfterMs;
}

export function DialogProvider({ children }: { children: ReactNode }) {
    const [stack, setStack] = useState<DialogState[]>([]);
    const handoffRef = useRef<FocusHandoff | null>(null);

    const api = useMemo<DialogApi>(() => {
        const originNow = (): FocusOrigin => {
            const focused = document.activeElement;
            const handoff = handoffRef.current;
            const strayed = focused === null || focused === document.body || !focused.isConnected || handoff?.root?.contains(focused) === true;
            return handoff !== null && strayed ? handoff.origin : focusOriginOf(focused);
        };
        return {
            alert: (input) => new Promise<void>((resolve) => {
                const dialog: DialogState = { id: nextDialogId(), origin: originNow(), kind: 'alert', options: normalizeAlert(input), resolve };
                setStack((s) => [...s, dialog]);
            }),
            confirm: (input) => new Promise<boolean>((resolve) => {
                const dialog: DialogState = { id: nextDialogId(), origin: originNow(), kind: 'confirm', options: normalizeConfirm(input), resolve };
                setStack((s) => [...s, dialog]);
            }),
            prompt: (input) => new Promise<string | null>((resolve) => {
                const dialog: DialogState = { id: nextDialogId(), origin: originNow(), kind: 'prompt', options: normalizePrompt(input), resolve };
                setStack((s) => [...s, dialog]);
            })
        };
    }, []);

    const closeDialog = useCallback((handoff: FocusHandoff) => {
        handoffRef.current = handoff;
        setStack((s) => s.filter((dialog) => dialog.id !== handoff.id));
    }, []);
    const settleHandoff = useCallback((id: number) => {
        if (handoffRef.current?.id === id) handoffRef.current = null;
    }, []);
    const fullscreen = useSyncExternalStore(subscribeToFullscreen, fullscreenElement, noFullscreenElement);
    const fullscreenShowsOnlyItself = showsOnlyItself(fullscreen);
    const target = fullscreen instanceof Element && !fullscreenShowsOnlyItself ? fullscreen : document.body;
    const [host] = useState(() => {
        const element = document.createElement('div');
        element.setAttribute('data-vora-dialog-host', '');
        return element;
    });
    const [heldKeys] = useState<KeyPresses>(() => new Map());
    const open = stack.length > 0;

    useEffect(() => {
        const press = (e: KeyboardEvent) => { pressOf(heldKeys, e); };
        const release = (e: KeyboardEvent) => { heldKeys.delete(e.key); };
        const forget = () => heldKeys.clear();
        window.addEventListener('keydown', press, true);
        window.addEventListener('keyup', release, true);
        window.addEventListener('blur', forget);
        return () => {
            window.removeEventListener('keydown', press, true);
            window.removeEventListener('keyup', release, true);
            window.removeEventListener('blur', forget);
        };
    }, [heldKeys]);

    useLayoutEffect(() => {
        if (!open) {
            host.remove();
            return;
        }
        if (host.parentNode === target) return;
        const focused = document.activeElement;
        const keepFocus = focused instanceof HTMLElement && host.contains(focused) ? focused : null;
        target.appendChild(host);
        keepFocus?.focus({ preventScroll: true });
    }, [host, open, target]);

    useEffect(() => () => host.remove(), [host]);

    useEffect(() => {
        if (open && fullscreenShowsOnlyItself) document.exitFullscreen().catch(() => undefined);
    }, [open, fullscreenShowsOnlyItself]);

    return (
        <DialogContext.Provider value={api}>
            {children}
            {open && createPortal(
                stack.map((dialog, idx) => (
                    <DialogShell
                        key={dialog.id}
                        dialog={dialog}
                        onClose={closeDialog}
                        settleHandoff={settleHandoff}
                        isTop={idx === stack.length - 1}
                        heldKeys={heldKeys}
                    />
                )),
                host
            )}
        </DialogContext.Provider>
    );
}

interface DialogShellProps {
    dialog: DialogState;
    onClose: (handoff: FocusHandoff) => void;
    settleHandoff: (id: number) => void;
    isTop: boolean;
    heldKeys: KeyPresses;
}

const answerKeys = ['Enter', 'Escape'];

function DialogShell({ dialog, onClose, settleHandoff, isTop, heldKeys }: DialogShellProps) {
    const rootRef = useRef<HTMLDivElement>(null);
    const inputRef = useRef<HTMLInputElement | HTMLTextAreaElement>(null);
    const confirmButtonRef = useRef<HTMLButtonElement>(null);
    const cancelButtonRef = useRef<HTMLButtonElement>(null);
    const heldSinceTopRef = useRef(new Set<string>());
    const freshEnterRef = useRef(false);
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
        onClose({ id: dialog.id, root: rootRef.current, origin: dialog.origin });
    }, [dialog, onClose]);

    const handleConfirm = useCallback(() => {
        if (dialog.kind === 'confirm') dialog.resolve(true);
        else if (dialog.kind === 'prompt') dialog.resolve(promptValue);
        else dialog.resolve();
        onClose({ id: dialog.id, root: rootRef.current, origin: dialog.origin });
    }, [dialog, promptValue, onClose]);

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
        freshEnterRef.current = false;
        heldSinceTopRef.current = new Set(answerKeys.filter(key => isHeld(heldKeys, key)));
    }, [isTop, heldKeys]);

    useEffect(() => {
        if (!isTop) return;
        const heldSinceTop = (e: KeyboardEvent) => {
            if (!heldSinceTopRef.current.has(e.key)) return false;
            if (pressOf(heldKeys, e).continuesHold) return true;
            heldSinceTopRef.current.delete(e.key);
            return false;
        };
        const handler = (e: KeyboardEvent) => {
            if (isComposing(e)) return;
            if (e.key === 'Escape') {
                e.preventDefault();
                const held = heldSinceTop(e);
                if (!e.repeat && !held) handleCancel();
            } else if (e.key === 'Tab') {
                if (rootRef.current) keepTabInside(rootRef.current, e);
            } else if (e.key === 'Enter') {
                const target = e.target;
                const inside = target instanceof Element && rootRef.current?.contains(target) === true;
                const held = heldSinceTop(e);
                if (!e.repeat && !held) freshEnterRef.current = true;
                if (held || (e.repeat && !freshEnterRef.current)) {
                    e.preventDefault();
                } else if (enterConfirms(target)) {
                    e.preventDefault();
                    handleConfirm();
                } else if (!inside) {
                    e.preventDefault();
                }
            }
        };
        const pullBack = (e: FocusEvent) => {
            if (rootRef.current) keepFocusInside(rootRef.current, e);
        };
        window.addEventListener('keydown', handler, true);
        document.addEventListener('focusin', pullBack);
        return () => {
            window.removeEventListener('keydown', handler, true);
            document.removeEventListener('focusin', pullBack);
        };
    }, [isTop, heldKeys, handleCancel, handleConfirm, enterConfirms]);

    useEffect(() => () => {
        returnFocusTo(dialog.origin);
        settleHandoff(dialog.id);
    }, [dialog.origin, settleHandoff, dialog.id]);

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
            <div className="bg-[var(--vora-bg-raised)] border border-[var(--vora-border-subtle)] rounded-[var(--vora-shape-dialog)] shadow-[var(--vora-shadow-overlay)] max-w-md w-full p-6">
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
                            className="mt-4 w-full bg-[var(--vora-bg-sunken)] border border-[var(--vora-border-subtle)] rounded-[var(--vora-shape-field)] px-3 py-2 text-[var(--vora-text-primary)] focus:outline-none focus:border-[var(--vora-accent-500)]"
                        />
                    ) : (
                        <input
                            ref={inputRef as React.RefObject<HTMLInputElement>}
                            type="text"
                            value={promptValue}
                            onChange={(e) => setPromptValue(e.target.value)}
                            placeholder={dialog.options.placeholder}
                            className="mt-4 w-full bg-[var(--vora-bg-sunken)] border border-[var(--vora-border-subtle)] rounded-[var(--vora-shape-field)] px-3 py-2 text-[var(--vora-text-primary)] focus:outline-none focus:border-[var(--vora-accent-500)]"
                        />
                    )
                )}

                <div className="mt-6 flex justify-end gap-2">
                    {dialog.kind !== 'alert' && (
                        <button
                            ref={cancelButtonRef}
                            type="button"
                            onClick={handleCancel}
                            className="vora-focus-fill px-4 py-2 rounded-[var(--vora-shape-button)] text-[var(--vora-text-secondary)] hover:bg-[var(--vora-bg-sunken)]"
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
                        className={`vora-focus-fill px-4 py-2 rounded-[var(--vora-shape-button)] text-[var(--vora-accent-contrast)] ${confirmClass}`}
                    >
                        {dialog.options.confirmText ?? (dialog.kind === 'alert' ? 'OK' : 'Confirm')}
                    </button>
                </div>
            </div>
        </div>
    );
}
