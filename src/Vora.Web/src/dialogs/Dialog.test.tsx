import { describe, it, expect, vi } from 'vitest';
import { render, screen, fireEvent, act, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { StrictMode, useState } from 'react';
import { DialogProvider } from './Dialog';
import { useDialog } from './useDialog';
import { Modal } from '../components/Common/Modal';
import { declarationsOf, readTokensCss, ruleComesAfter } from '../test/cssRules';
import { appRoot } from '../test/appRoot';

function AlertButton({ message = 'You clicked' }: { message?: string }) {
    const dialog = useDialog();
    return <button onClick={() => dialog.alert(message)}>Open Alert</button>;
}

function ConfirmButton({ onResult }: { onResult: (v: boolean) => void }) {
    const dialog = useDialog();
    return (
        <button
            onClick={async () => {
                const v = await dialog.confirm('Delete it?');
                onResult(v);
            }}
        >
            Open Confirm
        </button>
    );
}

function DeleteButton({ onResult }: { onResult: (v: boolean) => void }) {
    const dialog = useDialog();
    return (
        <button
            onClick={async () => {
                const v = await dialog.confirm({ message: 'Delete the library?', confirmText: 'Delete', tone: 'danger' });
                onResult(v);
            }}
        >
            Open Delete
        </button>
    );
}

function PromptButton({ onResult }: { onResult: (v: string | null) => void }) {
    const dialog = useDialog();
    return (
        <button
            onClick={async () => {
                const v = await dialog.prompt({ message: 'Enter:', defaultValue: 'preset' });
                onResult(v);
            }}
        >
            Open Prompt
        </button>
    );
}

describe('Dialog system', () => {
    it('alert renders message and resolves on confirm click', async () => {
        let resolved = false;

        function Inner() {
            const dialog = useDialog();
            return (
                <button
                    onClick={async () => {
                        await dialog.alert('Hello');
                        resolved = true;
                    }}
                >
                    Trigger
                </button>
            );
        }

        render(
            <DialogProvider>
                <Inner />
            </DialogProvider>
        );

        await userEvent.click(screen.getByText('Trigger'));
        expect(screen.getByText('Hello')).toBeInTheDocument();
        await userEvent.click(screen.getByText('OK'));
        // Allow promise microtask to flush
        await act(async () => {});
        expect(resolved).toBe(true);
        expect(screen.queryByText('Hello')).toBeNull();
    });

    it('alert from string normalizes to message', async () => {
        render(
            <DialogProvider>
                <AlertButton message="Just a string" />
            </DialogProvider>
        );
        await userEvent.click(screen.getByText('Open Alert'));
        expect(screen.getByText('Just a string')).toBeInTheDocument();
    });

    it('confirm resolves true on confirm and false on cancel', async () => {
        const results: boolean[] = [];

        render(
            <DialogProvider>
                <ConfirmButton onResult={(v) => results.push(v)} />
            </DialogProvider>
        );

        await userEvent.click(screen.getByText('Open Confirm'));
        await userEvent.click(screen.getByText('Confirm'));
        await act(async () => {});
        expect(results).toEqual([true]);

        await userEvent.click(screen.getByText('Open Confirm'));
        await userEvent.click(screen.getByText('Cancel'));
        await act(async () => {});
        expect(results).toEqual([true, false]);
    });

    it('prompt resolves with value on confirm and null on cancel', async () => {
        const results: (string | null)[] = [];

        render(
            <DialogProvider>
                <PromptButton onResult={(v) => results.push(v)} />
            </DialogProvider>
        );

        await userEvent.click(screen.getByText('Open Prompt'));
        const input = screen.getByDisplayValue('preset') as HTMLInputElement;
        await userEvent.clear(input);
        await userEvent.type(input, 'typed-value');
        await userEvent.click(screen.getByText('Confirm'));
        await act(async () => {});
        expect(results).toEqual(['typed-value']);

        await userEvent.click(screen.getByText('Open Prompt'));
        await userEvent.click(screen.getByText('Cancel'));
        await act(async () => {});
        expect(results).toEqual(['typed-value', null]);
    });

    it('Escape key cancels the top dialog', async () => {
        const results: boolean[] = [];

        render(
            <DialogProvider>
                <ConfirmButton onResult={(v) => results.push(v)} />
            </DialogProvider>
        );

        await userEvent.click(screen.getByText('Open Confirm'));
        fireEvent.keyDown(window, { key: 'Escape' });
        await act(async () => {});
        expect(results).toEqual([false]);
    });

    it('sits over a full-size player, so the player leaves its keys to it', async () => {
        render(
            <DialogProvider>
                <AlertButton />
            </DialogProvider>
        );

        await userEvent.click(screen.getByText('Open Alert'));

        const dialog = screen.getByRole('dialog');
        expect(dialog).toHaveAttribute('data-vora-over-player');
        expect(dialog.className).toContain('z-[100001]');
    });

    it('Enter key confirms non-prompt dialogs', async () => {
        const results: boolean[] = [];

        render(
            <DialogProvider>
                <ConfirmButton onResult={(v) => results.push(v)} />
            </DialogProvider>
        );

        await userEvent.click(screen.getByText('Open Confirm'));
        fireEvent.keyDown(window, { key: 'Enter' });
        await act(async () => {});
        expect(results).toEqual([true]);
    });

    it('Backdrop click cancels the dialog', async () => {
        const results: boolean[] = [];

        render(
            <DialogProvider>
                <ConfirmButton onResult={(v) => results.push(v)} />
            </DialogProvider>
        );

        await userEvent.click(screen.getByText('Open Confirm'));
        const backdrop = screen.getByRole('dialog');
        fireEvent.click(backdrop);
        await act(async () => {});
        expect(results).toEqual([false]);
    });

    it('useDialog throws when used outside DialogProvider', () => {
        // Suppress error output from the boundary
        const spy = console.error;
        console.error = () => {};
        try {
            expect(() => render(<AlertButton />)).toThrow(/DialogProvider/);
        } finally {
            console.error = spy;
        }
    });

    it('renders custom confirmText and cancelText', async () => {
        function Custom() {
            const dialog = useDialog();
            return (
                <button onClick={() => dialog.confirm({ message: 'x', confirmText: 'Yes please', cancelText: 'No thanks' })}>
                    Trigger
                </button>
            );
        }

        render(
            <DialogProvider>
                <Custom />
            </DialogProvider>
        );

        await userEvent.click(screen.getByText('Trigger'));
        expect(screen.getByText('Yes please')).toBeInTheDocument();
        expect(screen.getByText('No thanks')).toBeInTheDocument();
    });

    // The api object used to be rebuilt on every provider render, including each
    // time a dialog opened. Any effect depending on it re-ran then — the live TV
    // player's stream effect would restart the stream, and the tuners-in-use
    // alert it raises would have looped.
    it('hands consumers the same api across a dialog opening and closing', async () => {
        const seen: object[] = [];
        function Recorder() {
            const dialog = useDialog();
            seen.push(dialog);
            return <button onClick={() => dialog.alert('Stable?')}>Open</button>;
        }

        render(<DialogProvider><Recorder /></DialogProvider>);
        await userEvent.click(screen.getByText('Open'));
        expect(screen.getByText('Stable?')).toBeInTheDocument();
        await userEvent.click(screen.getByRole('button', { name: 'OK' }));

        expect(new Set(seen).size).toBe(1);
    });

    it('closes only itself on Escape over a page modal, and the modal takes the next Escape', async () => {
        const closeModal = vi.fn();
        const results: boolean[] = [];
        render(
            <DialogProvider>
                <Modal isOpen onClose={closeModal}>
                    <ConfirmButton onResult={v => results.push(v)} />
                </Modal>
            </DialogProvider>
        );

        await userEvent.click(screen.getByText('Open Confirm'));
        expect(screen.getByText('Delete it?')).toBeInTheDocument();

        fireEvent.keyDown(window, { key: 'Escape' });
        await act(async () => { });

        expect(screen.queryByText('Delete it?')).toBeNull();
        expect(results).toEqual([false]);
        expect(closeModal).not.toHaveBeenCalled();

        fireEvent.keyDown(window, { key: 'Escape' });
        expect(closeModal).toHaveBeenCalledOnce();
    });

    it('opens inside the element in browser fullscreen, so it shows over a fullscreen player, and back in the page after', async () => {
        const player = document.createElement('div');
        document.body.appendChild(player);
        let fullscreenElement: Element | null = player;
        Object.defineProperty(document, 'fullscreenElement', { configurable: true, get: () => fullscreenElement });
        render(
            <DialogProvider>
                <AlertButton />
            </DialogProvider>
        );

        await userEvent.click(screen.getByText('Open Alert'));
        expect(player).toContainElement(screen.getByRole('dialog'));

        fullscreenElement = null;
        act(() => { document.dispatchEvent(new Event('fullscreenchange')); });
        const dialog = screen.getByRole('dialog');
        expect(player).not.toContainElement(dialog);
        expect(document.body).toContainElement(dialog);

        fullscreenElement = player;
        act(() => { document.dispatchEvent(new Event('fullscreenchange')); });
        expect(player).toContainElement(screen.getByRole('dialog'));

        Reflect.deleteProperty(document, 'fullscreenElement');
        player.remove();
    });

    it('gives focus back to the control that opened it when it closes', async () => {
        render(
            <DialogProvider>
                <ConfirmButton onResult={() => { }} />
            </DialogProvider>
        );
        const opener = screen.getByText('Open Confirm');

        await userEvent.click(opener);
        expect(screen.getByRole('button', { name: 'Confirm' })).toHaveFocus();

        fireEvent.keyDown(window, { key: 'Escape' });
        await act(async () => { });

        expect(screen.queryByRole('dialog')).toBeNull();
        expect(opener).toHaveFocus();
    });

    it('leaves focus alone when its opener is gone, or something else took focus as it closed', async () => {
        function RemovesItself() {
            const dialog = useDialog();
            const [shown, setShown] = useState(true);
            return (
                <>
                    {shown && <button onClick={async () => { await dialog.alert('Done'); }}>Open Alert</button>}
                    <button onClick={() => setShown(false)}>Hide</button>
                    <input aria-label="Next" />
                </>
            );
        }
        render(
            <DialogProvider>
                <RemovesItself />
            </DialogProvider>
        );

        await userEvent.click(screen.getByText('Open Alert'));
        act(() => { fireEvent.click(screen.getByText('Hide')); });
        await userEvent.click(screen.getByRole('button', { name: 'OK' }));
        expect(document.activeElement).toBe(document.body);

        const next = screen.getByLabelText('Next');
        render(
            <DialogProvider>
                <ConfirmButton onResult={() => next.focus()} />
            </DialogProvider>
        );
        await userEvent.click(screen.getByText('Open Confirm'));
        await userEvent.click(screen.getByRole('button', { name: 'Confirm' }));
        expect(next).toHaveFocus();
    });

    it('opens a danger dialog on Cancel, the safe choice, as the TV apps do, and Enter there cancels', async () => {
        const results: boolean[] = [];
        render(
            <DialogProvider>
                <DeleteButton onResult={v => results.push(v)} />
            </DialogProvider>
        );

        await userEvent.click(screen.getByText('Open Delete'));
        expect(screen.getByRole('button', { name: 'Cancel' })).toHaveFocus();
        await userEvent.keyboard('{Enter}');
        await act(async () => { });

        expect(results).toEqual([false]);
        expect(screen.queryByRole('dialog')).toBeNull();
    });

    it('leaves Enter on Cancel to Cancel, so tabbing back to Cancel and pressing Enter does not delete', async () => {
        const results: boolean[] = [];
        render(
            <DialogProvider>
                <DeleteButton onResult={v => results.push(v)} />
            </DialogProvider>
        );

        await userEvent.click(screen.getByText('Open Delete'));
        await userEvent.tab();
        expect(screen.getByRole('button', { name: 'Delete' })).toHaveFocus();
        await userEvent.tab({ shift: true });
        expect(screen.getByRole('button', { name: 'Cancel' })).toHaveFocus();
        await userEvent.keyboard('{Enter}');
        await act(async () => { });

        expect(results).toEqual([false]);
        expect(screen.queryByRole('dialog')).toBeNull();
    });

    it('confirms once on Enter from the confirm button', async () => {
        const results: boolean[] = [];
        render(
            <DialogProvider>
                <DeleteButton onResult={v => results.push(v)} />
            </DialogProvider>
        );

        await userEvent.click(screen.getByText('Open Delete'));
        await userEvent.tab();
        expect(screen.getByRole('button', { name: 'Delete' })).toHaveFocus();
        await userEvent.keyboard('{Enter}');
        await act(async () => { });

        expect(results).toEqual([true]);
        expect(screen.queryByRole('dialog')).toBeNull();
    });

    it('ignores a held Enter, so holding OK on the page\'s Delete button never answers the dialog it opens', async () => {
        const results: boolean[] = [];
        render(
            <DialogProvider>
                <DeleteButton onResult={v => results.push(v)} />
                <ConfirmButton onResult={v => results.push(v)} />
            </DialogProvider>
        );

        await userEvent.click(screen.getByText('Open Delete'));
        const cancel = screen.getByRole('button', { name: 'Cancel' });
        expect(fireEvent.keyDown(cancel, { key: 'Enter', repeat: true })).toBe(false);
        await userEvent.tab();
        expect(fireEvent.keyDown(screen.getByRole('button', { name: 'Delete' }), { key: 'Enter', repeat: true })).toBe(false);
        await act(async () => { });
        expect(results).toEqual([]);
        expect(screen.getByRole('dialog')).toBeInTheDocument();
        fireEvent.keyDown(window, { key: 'Escape' });
        await act(async () => { });

        await userEvent.click(screen.getByText('Open Confirm'));
        fireEvent.keyDown(document.body, { key: 'Enter', repeat: true });
        await act(async () => { });
        expect(results).toEqual([false]);
        expect(screen.getByRole('dialog')).toBeInTheDocument();
    });

    it('does not delete on an Enter from the page body or the dialog itself; only the focused Delete button does', async () => {
        const results: boolean[] = [];
        render(
            <DialogProvider>
                <DeleteButton onResult={v => results.push(v)} />
            </DialogProvider>
        );

        await userEvent.click(screen.getByText('Open Delete'));
        screen.getByRole('button', { name: 'Cancel' }).blur();
        expect(document.activeElement).toBe(document.body);
        expect(fireEvent.keyDown(document.body, { key: 'Enter' })).toBe(false);
        await userEvent.click(screen.getByText('Delete the library?'));
        expect(screen.getByRole('dialog')).toHaveFocus();
        await userEvent.keyboard('{Enter}');
        await act(async () => { });

        expect(results).toEqual([]);
        expect(screen.getByRole('dialog')).toBeInTheDocument();
    });

    it('still confirms a plain confirm and dismisses an alert on an Enter from the page body or the dialog\'s text', async () => {
        const results: boolean[] = [];
        render(
            <DialogProvider>
                <ConfirmButton onResult={v => results.push(v)} />
                <AlertButton message="All done" />
            </DialogProvider>
        );

        await userEvent.click(screen.getByText('Open Confirm'));
        screen.getByRole('button', { name: 'Confirm' }).blur();
        fireEvent.keyDown(document.body, { key: 'Enter' });
        fireEvent.keyUp(document.body, { key: 'Enter' });
        await act(async () => { });
        expect(results).toEqual([true]);

        await userEvent.click(screen.getByText('Open Confirm'));
        await userEvent.click(screen.getByText('Delete it?'));
        expect(screen.getByRole('dialog')).toHaveFocus();
        await userEvent.keyboard('{Enter}');
        await act(async () => { });
        expect(results).toEqual([true, true]);

        await userEvent.click(screen.getByText('Open Alert'));
        screen.getByRole('button', { name: 'OK' }).blur();
        fireEvent.keyDown(document.body, { key: 'Enter' });
        await act(async () => { });
        expect(screen.queryByRole('dialog')).toBeNull();
    });

    it('swallows an Enter on a control outside the dialog, so the page behind never acts on it', async () => {
        const results: boolean[] = [];
        const behind = vi.fn();
        render(
            <DialogProvider>
                <ConfirmButton onResult={v => results.push(v)} />
                <button onClick={behind}>Behind</button>
            </DialogProvider>
        );

        await userEvent.click(screen.getByText('Open Confirm'));
        const outside = screen.getByText('Behind');
        expect(fireEvent.keyDown(outside, { key: 'Enter' })).toBe(false);
        await act(async () => { });

        expect(results).toEqual([]);
        expect(behind).not.toHaveBeenCalled();
        expect(screen.getByRole('dialog')).toBeInTheDocument();
    });

    it('keeps Tab and Shift+Tab inside the dialog, cycling round its controls', async () => {
        render(
            <DialogProvider>
                <button>Before</button>
                <PromptButton onResult={() => { }} />
                <button>After</button>
            </DialogProvider>,
            { container: appRoot() }
        );

        await userEvent.click(screen.getByText('Open Prompt'));
        const field = screen.getByDisplayValue('preset');
        const cancel = screen.getByRole('button', { name: 'Cancel' });
        const confirm = screen.getByRole('button', { name: 'Confirm' });
        expect(field).toHaveFocus();

        await userEvent.tab();
        expect(cancel).toHaveFocus();
        await userEvent.tab();
        expect(confirm).toHaveFocus();
        await userEvent.tab();
        expect(field).toHaveFocus();
        await userEvent.tab({ shift: true });
        expect(confirm).toHaveFocus();

        act(() => { screen.getByText('After').focus(); });
        expect(field).toHaveFocus();
        act(() => { screen.getByText('Before').focus(); });
        expect(field).toHaveFocus();

        await userEvent.click(screen.getByText('Enter:'));
        expect(screen.getByRole('dialog')).toHaveFocus();
        await userEvent.tab({ shift: true });
        expect(confirm).toHaveFocus();
    });

    it('leaves Enter to an input method that is still composing', async () => {
        const results: (string | null)[] = [];
        render(
            <DialogProvider>
                <PromptButton onResult={v => results.push(v)} />
            </DialogProvider>
        );

        await userEvent.click(screen.getByText('Open Prompt'));
        const field = screen.getByDisplayValue('preset');
        expect(fireEvent.keyDown(field, { key: 'Enter', isComposing: true })).toBe(true);
        await act(async () => { });
        expect(results).toEqual([]);

        fireEvent.keyDown(field, { key: 'Enter' });
        await act(async () => { });
        expect(results).toEqual(['preset']);
    });

    it('gives focus back to the first dialog\'s opener when a second dialog opens as the first closes', async () => {
        function DeleteThenTell() {
            const dialog = useDialog();
            return (
                <button
                    onClick={async () => {
                        if (await dialog.confirm('Remove it?')) await dialog.alert('Removed.');
                    }}
                >
                    Remove
                </button>
            );
        }
        render(
            <DialogProvider>
                <DeleteThenTell />
            </DialogProvider>
        );
        const opener = screen.getByText('Remove');

        await userEvent.click(opener);
        await userEvent.click(screen.getByRole('button', { name: 'Confirm' }));
        await act(async () => { });
        expect(screen.getByText('Removed.')).toBeInTheDocument();
        expect(screen.getByRole('button', { name: 'OK' })).toHaveFocus();

        await userEvent.click(screen.getByRole('button', { name: 'OK' }));
        await act(async () => { });
        expect(screen.queryByRole('dialog')).toBeNull();
        expect(opener).toHaveFocus();

        await userEvent.click(opener);
        const actEnvironment = Reflect.get(globalThis, 'IS_REACT_ACT_ENVIRONMENT');
        Reflect.set(globalThis, 'IS_REACT_ACT_ENVIRONMENT', false);
        try {
            const pressEnter = (target: Element) => {
                target.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', bubbles: true, cancelable: true }));
                target.dispatchEvent(new KeyboardEvent('keyup', { key: 'Enter', bubbles: true, cancelable: true }));
            };
            pressEnter(screen.getByRole('button', { name: 'Confirm' }));
            await waitFor(() => expect(screen.getByRole('button', { name: 'OK' })).toHaveFocus());
            pressEnter(screen.getByRole('button', { name: 'OK' }));
            await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull());
            expect(opener).toHaveFocus();
        } finally {
            Reflect.set(globalThis, 'IS_REACT_ACT_ENVIRONMENT', actEnvironment);
        }
    });

    it('cancels on Space from Cancel', async () => {
        const results: boolean[] = [];
        render(
            <DialogProvider>
                <DeleteButton onResult={v => results.push(v)} />
            </DialogProvider>
        );

        await userEvent.click(screen.getByText('Open Delete'));
        screen.getByRole('button', { name: 'Cancel' }).focus();
        await userEvent.keyboard(' ');
        await act(async () => { });

        expect(results).toEqual([false]);
    });

    it('submits a prompt on Enter in its field, and cancels it on Enter from Cancel', async () => {
        const results: (string | null)[] = [];
        render(
            <DialogProvider>
                <PromptButton onResult={v => results.push(v)} />
            </DialogProvider>
        );

        await userEvent.click(screen.getByText('Open Prompt'));
        const input = screen.getByDisplayValue('preset');
        await userEvent.clear(input);
        await userEvent.type(input, 'typed-value{Enter}');
        await act(async () => { });
        expect(results).toEqual(['typed-value']);

        await userEvent.click(screen.getByText('Open Prompt'));
        screen.getByRole('button', { name: 'Cancel' }).focus();
        await userEvent.keyboard('{Enter}');
        await act(async () => { });
        expect(results).toEqual(['typed-value', null]);
    });

    it('gives focus back to its opener under StrictMode', async () => {
        render(
            <StrictMode>
                <DialogProvider>
                    <ConfirmButton onResult={() => { }} />
                </DialogProvider>
            </StrictMode>
        );
        const opener = screen.getByText('Open Confirm');

        await userEvent.click(opener);
        expect(screen.getByRole('button', { name: 'Confirm' })).toHaveFocus();

        fireEvent.keyDown(window, { key: 'Escape' });
        await act(async () => { });

        expect(screen.queryByRole('dialog')).toBeNull();
        expect(opener).toHaveFocus();
    });

    it('keeps a prompt, its text, its focus and its opener as the page goes in and out of fullscreen', async () => {
        const player = document.createElement('div');
        document.body.appendChild(player);
        let fullscreenElement: Element | null = null;
        Object.defineProperty(document, 'fullscreenElement', { configurable: true, get: () => fullscreenElement });
        const results: (string | null)[] = [];
        render(
            <DialogProvider>
                <PromptButton onResult={v => results.push(v)} />
            </DialogProvider>
        );
        const opener = screen.getByText('Open Prompt');

        await userEvent.click(opener);
        const dialog = screen.getByRole('dialog');
        const field = screen.getByDisplayValue('preset');
        await userEvent.type(field, ' and more');

        fullscreenElement = player;
        act(() => { document.dispatchEvent(new Event('fullscreenchange')); });
        expect(screen.getByRole('dialog')).toBe(dialog);
        expect(player).toContainElement(dialog);
        expect(field).toHaveValue('preset and more');
        expect(field).toHaveFocus();

        fullscreenElement = null;
        act(() => { document.dispatchEvent(new Event('fullscreenchange')); });
        expect(screen.getByRole('dialog')).toBe(dialog);
        expect(player).not.toContainElement(dialog);
        expect(field).toHaveFocus();

        fireEvent.keyDown(window, { key: 'Escape' });
        await act(async () => { });
        expect(results).toEqual([null]);
        expect(opener).toHaveFocus();

        Reflect.deleteProperty(document, 'fullscreenElement');
        player.remove();
    });

    it.each(['iframe', 'video'] as const)('opens in the page over a fullscreen %s, which shows nothing else, and leaves fullscreen so it is seen', async (tag) => {
        const media = document.createElement(tag);
        document.body.appendChild(media);
        Object.defineProperty(document, 'fullscreenElement', { configurable: true, get: () => media });
        const exitFullscreen = vi.fn(() => Promise.resolve());
        Object.defineProperty(document, 'exitFullscreen', { configurable: true, value: exitFullscreen });
        render(
            <DialogProvider>
                <AlertButton />
            </DialogProvider>
        );

        await userEvent.click(screen.getByText('Open Alert'));
        const dialog = screen.getByRole('dialog');
        expect(media).not.toContainElement(dialog);
        expect(document.body).toContainElement(dialog);
        expect(exitFullscreen).toHaveBeenCalledOnce();

        Reflect.deleteProperty(document, 'exitFullscreen');
        Reflect.deleteProperty(document, 'fullscreenElement');
        media.remove();
    });

    it('leaves the Enter that ends a Safari composition to the input method (keyCode 229)', async () => {
        const results: (string | null)[] = [];
        render(
            <DialogProvider>
                <PromptButton onResult={v => results.push(v)} />
            </DialogProvider>
        );

        await userEvent.click(screen.getByText('Open Prompt'));
        const field = screen.getByDisplayValue('preset');
        expect(fireEvent.keyDown(field, { key: 'Enter', keyCode: 229 })).toBe(true);
        await act(async () => { });
        expect(results).toEqual([]);
        expect(screen.getByRole('dialog')).toBeInTheDocument();
    });

    it('swallows a held Enter only until a fresh Enter, so holding Enter in a note keeps adding lines', async () => {
        const results: (string | null)[] = [];
        function NoteButton() {
            const dialog = useDialog();
            return <button onClick={async () => results.push(await dialog.prompt({ message: 'Note', multiline: true }))}>Open Note</button>;
        }
        render(
            <DialogProvider>
                <NoteButton />
            </DialogProvider>
        );

        await userEvent.click(screen.getByText('Open Note'));
        const note = screen.getByRole('textbox');
        expect(fireEvent.keyDown(note, { key: 'Enter', repeat: true })).toBe(false);
        expect(fireEvent.keyDown(note, { key: 'Enter' })).toBe(true);
        expect(fireEvent.keyDown(note, { key: 'Enter', repeat: true })).toBe(true);
        expect(fireEvent.keyDown(note, { key: 'Enter', repeat: true })).toBe(true);
        await act(async () => { });
        expect(results).toEqual([]);
        expect(screen.getByRole('dialog')).toBeInTheDocument();
    });

    it('waits for an Enter already down when it opened to be let go, where the browser never flags a held key as repeat', async () => {
        const results: boolean[] = [];
        render(
            <DialogProvider>
                <ConfirmButton onResult={v => results.push(v)} />
            </DialogProvider>
        );

        fireEvent.keyDown(screen.getByText('Open Confirm'), { key: 'Enter' });
        await userEvent.click(screen.getByText('Open Confirm'));
        const confirm = screen.getByRole('button', { name: 'Confirm' });
        expect(confirm).toHaveFocus();

        expect(fireEvent.keyDown(confirm, { key: 'Enter' })).toBe(false);
        expect(fireEvent.keyDown(confirm, { key: 'Enter' })).toBe(false);
        await act(async () => { });
        expect(results).toEqual([]);
        expect(screen.getByRole('dialog')).toBeInTheDocument();

        fireEvent.keyUp(confirm, { key: 'Enter' });
        fireEvent.keyDown(confirm, { key: 'Enter' });
        await act(async () => { });
        expect(results).toEqual([true]);
    });

    it('counts an Enter whose keyup never came as let go a second after its last keydown, as after Cmd+Enter on macOS', async () => {
        let now = 1_000_000;
        const clock = vi.spyOn(Date, 'now').mockImplementation(() => now);
        const results: boolean[] = [];
        render(
            <DialogProvider>
                <ConfirmButton onResult={v => results.push(v)} />
            </DialogProvider>
        );

        fireEvent.keyDown(screen.getByText('Open Confirm'), { key: 'Enter', metaKey: true });
        await userEvent.click(screen.getByText('Open Confirm'));
        const confirm = screen.getByRole('button', { name: 'Confirm' });
        now += 400;
        expect(fireEvent.keyDown(confirm, { key: 'Enter' })).toBe(false);
        await act(async () => { });
        expect(results).toEqual([]);

        now += 1500;
        fireEvent.keyDown(confirm, { key: 'Enter' });
        await act(async () => { });
        expect(results).toEqual([true]);
        clock.mockRestore();
    });

    it('answers the first Enter when the last one, with no keyup, was over a second before it opened', async () => {
        let now = 1_000_000;
        const clock = vi.spyOn(Date, 'now').mockImplementation(() => now);
        const results: boolean[] = [];
        render(
            <DialogProvider>
                <ConfirmButton onResult={v => results.push(v)} />
            </DialogProvider>
        );

        fireEvent.keyDown(document.body, { key: 'Enter' });
        now += 1500;
        await userEvent.click(screen.getByText('Open Confirm'));
        fireEvent.keyDown(screen.getByRole('button', { name: 'Confirm' }), { key: 'Enter' });
        await act(async () => { });
        expect(results).toEqual([true]);
        clock.mockRestore();
    });

    it('forgets an Enter held when it opened once the window loses focus, so the next Enter answers', async () => {
        const results: boolean[] = [];
        render(
            <DialogProvider>
                <ConfirmButton onResult={v => results.push(v)} />
            </DialogProvider>
        );

        fireEvent.keyDown(screen.getByText('Open Confirm'), { key: 'Enter' });
        await userEvent.click(screen.getByText('Open Confirm'));
        const confirm = screen.getByRole('button', { name: 'Confirm' });
        expect(fireEvent.keyDown(confirm, { key: 'Enter' })).toBe(false);
        await act(async () => { });
        expect(results).toEqual([]);

        fireEvent.blur(window);
        fireEvent.keyDown(confirm, { key: 'Enter' });
        await act(async () => { });
        expect(results).toEqual([true]);
    });

    it('waits for an Escape already down when it opened to be let go before it cancels', async () => {
        const closeModal = vi.fn();
        const results: boolean[] = [];
        render(
            <DialogProvider>
                <Modal isOpen onClose={closeModal}>
                    <ConfirmButton onResult={v => results.push(v)} />
                </Modal>
            </DialogProvider>
        );

        fireEvent.keyDown(document.body, { key: 'Escape' });
        expect(closeModal).toHaveBeenCalledOnce();
        await userEvent.click(screen.getByText('Open Confirm'));

        expect(fireEvent.keyDown(window, { key: 'Escape' })).toBe(false);
        await act(async () => { });
        expect(results).toEqual([]);
        expect(closeModal).toHaveBeenCalledOnce();

        fireEvent.keyUp(window, { key: 'Escape' });
        fireEvent.keyDown(window, { key: 'Escape' });
        await act(async () => { });
        expect(results).toEqual([false]);
        expect(closeModal).toHaveBeenCalledOnce();
    });

    it('waits for a held Enter to be let go when it comes back to the top as the dialog over it closes', async () => {
        const results: string[] = [];
        function TwoStep() {
            const dialog = useDialog();
            return (
                <button onClick={async () => {
                    const first = dialog.confirm('First?');
                    await dialog.confirm('Second?');
                    results.push('second');
                    if (await first) results.push('first');
                }}>Open Both</button>
            );
        }
        render(
            <DialogProvider>
                <TwoStep />
            </DialogProvider>
        );

        await userEvent.click(screen.getByText('Open Both'));
        expect(screen.getByText('Second?')).toBeInTheDocument();
        const confirms = screen.getAllByRole('button', { name: 'Confirm' });
        expect(confirms[confirms.length - 1]).toHaveFocus();
        fireEvent.keyDown(confirms[confirms.length - 1], { key: 'Enter' });
        await act(async () => { });
        expect(results).toEqual(['second']);
        expect(screen.getByText('First?')).toBeInTheDocument();

        expect(fireEvent.keyDown(screen.getByRole('button', { name: 'Confirm' }), { key: 'Enter' })).toBe(false);
        await act(async () => { });
        expect(results).toEqual(['second']);

        fireEvent.keyUp(window, { key: 'Enter' });
        fireEvent.keyDown(screen.getByRole('button', { name: 'Confirm' }), { key: 'Enter' });
        await act(async () => { });
        expect(results).toEqual(['second', 'first']);
    });

    it('pulls focus that strays to the page behind back into the dialog, to the last control after a Shift+Tab', async () => {
        render(
            <DialogProvider>
                <button>Page</button>
                <PromptButton onResult={() => { }} />
            </DialogProvider>,
            { container: appRoot() }
        );

        await userEvent.click(screen.getByText('Open Prompt'));
        const field = screen.getByDisplayValue('preset');
        const cancel = screen.getByRole('button', { name: 'Cancel' });
        const confirm = screen.getByRole('button', { name: 'Confirm' });

        act(() => { screen.getByText('Page').focus(); });
        expect(field).toHaveFocus();

        act(() => { cancel.focus(); });
        expect(fireEvent.keyDown(cancel, { key: 'Tab', shiftKey: true })).toBe(true);
        act(() => { screen.getByText('Page').focus(); });
        expect(confirm).toHaveFocus();
    });

    it('closes one layer per Escape, so a held Escape closes the dialog and leaves the page modal under it open', async () => {
        const closeModal = vi.fn();
        const results: boolean[] = [];
        render(
            <DialogProvider>
                <Modal isOpen onClose={closeModal}>
                    <ConfirmButton onResult={v => results.push(v)} />
                </Modal>
            </DialogProvider>
        );

        await userEvent.click(screen.getByText('Open Confirm'));
        expect(fireEvent.keyDown(window, { key: 'Escape', repeat: true })).toBe(false);
        expect(screen.getByText('Delete it?')).toBeInTheDocument();

        fireEvent.keyDown(window, { key: 'Escape' });
        await act(async () => { });
        expect(results).toEqual([false]);
        expect(fireEvent.keyDown(window, { key: 'Escape', repeat: true })).toBe(false);
        expect(fireEvent.keyDown(window, { key: 'Escape', repeat: true })).toBe(false);
        expect(closeModal).not.toHaveBeenCalled();

        fireEvent.keyDown(window, { key: 'Escape' });
        expect(closeModal).toHaveBeenCalledOnce();
    });

    it('gives focus to the nearest focusable layer it opened in when a modal closes and alerts in one go', async () => {
        function Player() {
            const dialog = useDialog();
            const [open, setOpen] = useState(true);
            return (
                <div data-testid="player" tabIndex={-1}>
                    <Modal isOpen={open} onClose={() => setOpen(false)}>
                        <button onClick={async () => { setOpen(false); await dialog.alert('Scheduled.'); }}>Schedule</button>
                    </Modal>
                </div>
            );
        }
        render(
            <DialogProvider>
                <Player />
            </DialogProvider>
        );

        await userEvent.click(screen.getByRole('button', { name: 'Schedule' }));
        expect(screen.getByRole('button', { name: 'OK' })).toHaveFocus();
        await userEvent.click(screen.getByRole('button', { name: 'OK' }));
        await act(async () => { });

        expect(screen.queryByRole('dialog')).toBeNull();
        expect(screen.getByTestId('player')).toHaveFocus();
    });

    it('closes only the dialog that asked to close', async () => {
        function TwoAlerts() {
            const dialog = useDialog();
            return <button onClick={() => { void dialog.alert('First'); void dialog.alert('Second'); }}>Open Both</button>;
        }
        render(
            <DialogProvider>
                <TwoAlerts />
            </DialogProvider>
        );

        await userEvent.click(screen.getByText('Open Both'));
        const [first] = screen.getAllByRole('dialog');
        fireEvent.click(first);
        await act(async () => { });

        expect(screen.queryByText('First')).toBeNull();
        expect(screen.getByText('Second')).toBeInTheDocument();
    });

    it('focuses its buttons as a fill inside its own portal scope, outside the client and admin wrappers', async () => {
        render(
            <div data-vora-client="">
                <DialogProvider>
                    <ConfirmButton onResult={() => { }} />
                    <DeleteButton onResult={() => { }} />
                </DialogProvider>
            </div>
        );

        await userEvent.click(screen.getByText('Open Confirm'));
        const dialog = screen.getByRole('dialog');
        expect(dialog).toHaveAttribute('data-vora-portal', '');
        expect(dialog.closest('[data-vora-client], [data-vora-admin]')).toBeNull();
        const cancel = screen.getByRole('button', { name: 'Cancel' });
        const confirm = screen.getByRole('button', { name: 'Confirm' });
        expect(cancel).toHaveClass('vora-button', 'vora-button-secondary', 'vora-focus-fill');
        expect(cancel).not.toHaveAttribute('data-filled');
        expect(confirm).toHaveClass('vora-button', 'vora-button-primary', 'vora-focus-fill');
        expect(confirm).toHaveAttribute('data-filled', 'true');
        expect(confirm).not.toHaveAttribute('data-tone');
        fireEvent.keyDown(window, { key: 'Escape' });
        await act(async () => { });

        await userEvent.click(screen.getByText('Open Delete'));
        const remove = screen.getByRole('button', { name: 'Delete' });
        expect(remove).toHaveClass('vora-button', 'vora-button-danger', 'vora-focus-fill');
        expect(remove).toHaveAttribute('data-filled', 'true');
        expect(remove).toHaveAttribute('data-tone', 'danger');
    });

    it('gives a button in a portal the fill, text and border a theme or template sets', () => {
        const secondary = declarationsOf(readTokensCss(), ':is([data-vora-portal], [data-vora-admin]) .vora-button-secondary');
        expect(secondary).toContain('background: var(--vora-button-fill, var(--vora-bg-surface))');
        expect(secondary).toContain('color: var(--vora-button-text, var(--vora-text-primary))');
        expect(secondary).toContain('border: 1px solid var(--vora-button-border, var(--vora-border-strong))');
    });

    it('styles a portal scope the way the client wrapper styles focus: fills for buttons, the ring for fields', () => {
        const tokensCss = readTokensCss();
        const deeper = (token: string) => `color-mix(in srgb, var(${token}) 65%, var(--vora-text-primary))`;
        expect(declarationsOf(tokensCss, '[data-vora-portal] .vora-focus-fill.vora-focus-fill:not(:disabled):focus-visible'))
            .toEqual(declarationsOf(tokensCss, '[data-vora-client] .vora-focus-fill.vora-focus-fill:not(:disabled):focus-visible'));
        expect(declarationsOf(tokensCss, '[data-vora-portal] .vora-focus-fill.vora-focus-fill:not(:disabled):focus-visible'))
            .toEqual(['outline: none', 'background: var(--vora-focus-fill, var(--vora-accent-500))', 'border-color: var(--vora-focus-fill, var(--vora-accent-500))', 'color: var(--vora-focus-text, var(--vora-accent-contrast))']);
        expect(declarationsOf(tokensCss, '[data-vora-portal] .vora-focus-fill[data-filled="true"]:not(:disabled):focus-visible'))
            .toEqual([`background: var(--vora-focus-fill, ${deeper('--vora-accent-500')})`, `border-color: var(--vora-focus-fill, ${deeper('--vora-accent-500')})`]);
        expect(declarationsOf(tokensCss, '[data-vora-portal] .vora-focus-fill[data-filled="true"][data-tone="danger"]:not(:disabled):focus-visible'))
            .toEqual([`background: ${deeper('--vora-danger-500')}`, `border-color: ${deeper('--vora-danger-500')}`]);
        expect(declarationsOf(tokensCss, '[data-vora-portal] .vora-focus-fill[data-filled="true"][data-tone="success"]:not(:disabled):focus-visible'))
            .toEqual([`background: ${deeper('--vora-success-500')}`, `border-color: ${deeper('--vora-success-500')}`]);
        expect(ruleComesAfter(tokensCss, '[data-vora-portal] .vora-focus-fill[data-filled="true"]:not(:disabled):focus-visible', '[data-vora-portal] .vora-focus-fill.vora-focus-fill:not(:disabled):focus-visible')).toBe(true);
        expect(declarationsOf(tokensCss, '[data-vora-portal] :is(input, textarea, select):focus-visible'))
            .toEqual(declarationsOf(tokensCss, '[data-vora-client] *:focus-visible'));
    });

    it('renders inside the data-vora-dialog-host element, whose rule resets the font, its features, smoothing and colour the client wrapper sets', async () => {
        const tokensCss = readTokensCss();
        expect(declarationsOf(tokensCss, '[data-vora-dialog-host]')).toEqual([
            'font-family: var(--default-font-family, ui-sans-serif, system-ui, sans-serif, "Apple Color Emoji", "Segoe UI Emoji", "Segoe UI Symbol", "Noto Color Emoji")',
            'font-feature-settings: var(--default-font-feature-settings, normal)',
            'font-variation-settings: var(--default-font-variation-settings, normal)',
            '-webkit-font-smoothing: auto',
            '-moz-osx-font-smoothing: auto',
            'color: CanvasText',
        ]);
        const client = declarationsOf(tokensCss, '[data-vora-client]').map(declaration => declaration.split(':')[0]);
        expect(client).toEqual(expect.arrayContaining(['font-family', 'font-feature-settings', '-webkit-font-smoothing', '-moz-osx-font-smoothing', 'color']));

        render(
            <DialogProvider>
                <div data-vora-client="">
                    <AlertButton />
                </div>
            </DialogProvider>
        );
        await userEvent.click(screen.getByText('Open Alert'));

        expect(screen.getByRole('dialog').parentElement).toHaveAttribute('data-vora-dialog-host');
    });
});
