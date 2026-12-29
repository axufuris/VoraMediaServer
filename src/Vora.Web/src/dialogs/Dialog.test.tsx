import { describe, it, expect, vi } from 'vitest';
import { render, screen, fireEvent, act } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { StrictMode, useState } from 'react';
import { DialogProvider } from './Dialog';
import { useDialog } from './useDialog';
import { Modal } from '../components/Common/Modal';
import { declarationsOf, readTokensCss, ruleComesAfter } from '../test/cssRules';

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
        expect(dialog.parentElement).toBe(document.body);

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

    it('leaves Enter on Cancel to Cancel, so tabbing to Cancel and pressing Enter does not delete', async () => {
        const results: boolean[] = [];
        render(
            <DialogProvider>
                <DeleteButton onResult={v => results.push(v)} />
            </DialogProvider>
        );

        await userEvent.click(screen.getByText('Open Delete'));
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
        await userEvent.keyboard('{Enter}');
        await act(async () => { });

        expect(results).toEqual([true]);
        expect(screen.queryByRole('dialog')).toBeNull();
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
        expect(cancel).toHaveClass('vora-focus-fill');
        expect(cancel).not.toHaveAttribute('data-filled');
        expect(confirm).toHaveClass('vora-focus-fill');
        expect(confirm).toHaveAttribute('data-filled', 'true');
        expect(confirm).not.toHaveAttribute('data-tone');
        fireEvent.keyDown(window, { key: 'Escape' });
        await act(async () => { });

        await userEvent.click(screen.getByText('Open Delete'));
        const remove = screen.getByRole('button', { name: 'Delete' });
        expect(remove).toHaveClass('vora-focus-fill');
        expect(remove).toHaveAttribute('data-filled', 'true');
        expect(remove).toHaveAttribute('data-tone', 'danger');
    });

    it('styles a portal scope the way the client wrapper styles focus: fills for buttons, the ring for fields', () => {
        const tokensCss = readTokensCss();
        const deeper = (token: string) => `color-mix(in srgb, var(${token}) 65%, var(--vora-text-primary))`;
        expect(declarationsOf(tokensCss, '[data-vora-portal] .vora-focus-fill.vora-focus-fill:not(:disabled):focus-visible'))
            .toEqual(declarationsOf(tokensCss, '[data-vora-client] .vora-focus-fill.vora-focus-fill:not(:disabled):focus-visible'));
        expect(declarationsOf(tokensCss, '[data-vora-portal] .vora-focus-fill.vora-focus-fill:not(:disabled):focus-visible'))
            .toEqual(['outline: none', 'background: var(--vora-accent-500)', 'border-color: var(--vora-accent-500)', 'color: var(--vora-accent-contrast)']);
        expect(declarationsOf(tokensCss, '[data-vora-portal] .vora-focus-fill[data-filled="true"]:not(:disabled):focus-visible'))
            .toEqual([`background: ${deeper('--vora-accent-500')}`, `border-color: ${deeper('--vora-accent-500')}`]);
        expect(declarationsOf(tokensCss, '[data-vora-portal] .vora-focus-fill[data-filled="true"][data-tone="danger"]:not(:disabled):focus-visible'))
            .toEqual([`background: ${deeper('--vora-danger-500')}`, `border-color: ${deeper('--vora-danger-500')}`]);
        expect(declarationsOf(tokensCss, '[data-vora-portal] .vora-focus-fill[data-filled="true"][data-tone="success"]:not(:disabled):focus-visible'))
            .toEqual([`background: ${deeper('--vora-success-500')}`, `border-color: ${deeper('--vora-success-500')}`]);
        expect(ruleComesAfter(tokensCss, '[data-vora-portal] .vora-focus-fill[data-filled="true"]:not(:disabled):focus-visible', '[data-vora-portal] .vora-focus-fill.vora-focus-fill:not(:disabled):focus-visible')).toBe(true);
        expect(declarationsOf(tokensCss, '[data-vora-portal] :is(input, textarea, select):focus-visible'))
            .toEqual(declarationsOf(tokensCss, '[data-vora-client] *:focus-visible'));
    });
});
