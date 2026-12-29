import { describe, it, expect, vi } from 'vitest';
import { act, render, screen, fireEvent } from '@testing-library/react';
import { Modal, ModalHeader, ModalBody, ModalFooter } from './Modal';
import { appRoot } from '../../test/appRoot';

describe('Modal', () => {
    it('renders nothing when isOpen is false', () => {
        render(
            <Modal isOpen={false} onClose={() => { }}>
                <p>Hidden content</p>
            </Modal>
        );
        expect(screen.queryByText('Hidden content')).toBeNull();
    });

    it('renders children when isOpen is true', () => {
        render(
            <Modal isOpen={true} onClose={() => { }}>
                <p>Visible content</p>
            </Modal>
        );
        expect(screen.getByText('Visible content')).toBeInTheDocument();
    });

    it('sets role="dialog" and aria-modal="true" for accessibility', () => {
        render(
            <Modal isOpen={true} onClose={() => { }}>
                <p>x</p>
            </Modal>
        );
        const dialog = screen.getByRole('dialog');
        expect(dialog).toHaveAttribute('aria-modal', 'true');
    });

    it('lets a dialog taller than the window scroll, whatever card class it passes', () => {
        const { container } = render(
            <Modal isOpen={true} onClose={() => { }} cardClassName="p-6">
                <p>Tall form</p>
            </Modal>
        );
        const overlay = container.firstChild as HTMLElement;
        expect(overlay.className).toContain('overflow-y-auto');
        expect(overlay.className).not.toContain('items-center');
        expect(screen.getByRole('dialog').className).toContain('my-auto');
    });

    it('fires onClose when backdrop is clicked and closeOnBackdropClick is true', () => {
        const onClose = vi.fn();
        const { container } = render(
            <Modal isOpen={true} onClose={onClose} closeOnBackdropClick>
                <p>Body</p>
            </Modal>
        );
        const overlay = container.firstChild as HTMLElement;
        fireEvent.click(overlay);
        expect(onClose).toHaveBeenCalledOnce();
    });

    it('does not fire onClose when backdrop is clicked and closeOnBackdropClick is false', () => {
        const onClose = vi.fn();
        const { container } = render(
            <Modal isOpen={true} onClose={onClose}>
                <p>Body</p>
            </Modal>
        );
        const overlay = container.firstChild as HTMLElement;
        fireEvent.click(overlay);
        expect(onClose).not.toHaveBeenCalled();
    });

    it('does not fire onClose when card body is clicked (event stopPropagation)', () => {
        const onClose = vi.fn();
        render(
            <Modal isOpen={true} onClose={onClose} closeOnBackdropClick>
                <p>Body</p>
            </Modal>
        );
        fireEvent.click(screen.getByText('Body'));
        expect(onClose).not.toHaveBeenCalled();
    });

    it('fires onClose when Escape pressed and closeOnEscape is true (default)', () => {
        const onClose = vi.fn();
        render(
            <Modal isOpen={true} onClose={onClose}>
                <p>x</p>
            </Modal>
        );
        fireEvent.keyDown(window, { key: 'Escape' });
        expect(onClose).toHaveBeenCalledOnce();
    });

    it('does not fire onClose on Escape when closeOnEscape is false', () => {
        const onClose = vi.fn();
        render(
            <Modal isOpen={true} onClose={onClose} closeOnEscape={false}>
                <p>x</p>
            </Modal>
        );
        fireEvent.keyDown(window, { key: 'Escape' });
        expect(onClose).not.toHaveBeenCalled();
    });

    it('leaves Escape to a full-size player it was left under, and keeps its own Escape inside one', () => {
        const player = document.createElement('div');
        player.setAttribute('data-vora-full-player', '');
        document.body.appendChild(player);
        const underneath = vi.fn();
        const inside = vi.fn();
        render(
            <Modal isOpen={true} onClose={underneath}>
                <p>Edit metadata</p>
            </Modal>
        );
        const saveStation = render(
            <Modal isOpen={true} onClose={inside}>
                <p>Save station</p>
            </Modal>,
            { container: player }
        );

        fireEvent.keyDown(window, { key: 'Escape' });
        expect(inside).toHaveBeenCalledOnce();
        expect(underneath).not.toHaveBeenCalled();

        saveStation.unmount();
        fireEvent.keyDown(window, { key: 'Escape' });
        expect(underneath).not.toHaveBeenCalled();

        player.remove();
        fireEvent.keyDown(window, { key: 'Escape' });
        expect(underneath).toHaveBeenCalledOnce();
    });

    it('closes only the modal opened last on Escape, then the one under it', () => {
        const outer = vi.fn();
        const inner = vi.fn();
        render(
            <Modal isOpen={true} onClose={outer}>
                <p>Edit library</p>
            </Modal>
        );
        const folders = render(
            <Modal isOpen={true} onClose={inner} zIndex="z-[210]">
                <p>Pick a folder</p>
            </Modal>
        );

        fireEvent.keyDown(window, { key: 'Escape' });
        expect(inner).toHaveBeenCalledOnce();
        expect(outer).not.toHaveBeenCalled();

        folders.unmount();
        fireEvent.keyDown(window, { key: 'Escape' });
        expect(outer).toHaveBeenCalledOnce();
        expect(inner).toHaveBeenCalledOnce();
    });

    it('lets a modal that keeps its Escape hold it for the modals under it', () => {
        const outer = vi.fn();
        render(
            <Modal isOpen={true} onClose={outer}>
                <p>Outgoing webhook</p>
            </Modal>
        );
        render(
            <Modal isOpen={true} onClose={() => { }} closeOnEscape={false}>
                <p>Copy the secret</p>
            </Modal>
        );

        fireEvent.keyDown(window, { key: 'Escape' });
        expect(outer).not.toHaveBeenCalled();
    });

    it('leaves an Escape something inside it already answered, and claims the ones it answers', () => {
        const onClose = vi.fn();
        render(
            <Modal isOpen={true} onClose={onClose}>
                <input aria-label="Name" onKeyDown={e => { if (e.key === 'Escape') e.preventDefault(); }} />
            </Modal>
        );

        fireEvent.keyDown(screen.getByLabelText('Name'), { key: 'Escape' });
        expect(onClose).not.toHaveBeenCalled();

        const event = new KeyboardEvent('keydown', { key: 'Escape', bubbles: true, cancelable: true });
        act(() => { window.dispatchEvent(event); });
        expect(onClose).toHaveBeenCalledOnce();
        expect(event.defaultPrevented).toBe(true);
    });

    it('closes through the latest onClose without listening again on each render', () => {
        const first = vi.fn();
        const latest = vi.fn();
        const add = vi.spyOn(window, 'addEventListener');
        const view = render(
            <Modal isOpen={true} onClose={first}>
                <p>x</p>
            </Modal>
        );
        const keyListeners = () => add.mock.calls.filter(([type]) => type === 'keydown').length;
        const before = keyListeners();
        view.rerender(
            <Modal isOpen={true} onClose={latest}>
                <p>x</p>
            </Modal>
        );
        expect(keyListeners()).toBe(before);
        add.mockRestore();

        fireEvent.keyDown(window, { key: 'Escape' });
        expect(first).not.toHaveBeenCalled();
        expect(latest).toHaveBeenCalledOnce();
    });

    it('leaves Tab inside a date field to the browser, so it moves between the day, month and year', () => {
        render(
            <>
                <button type="button">Page</button>
                <Modal isOpen onClose={() => { }}>
                    <input type="date" aria-label="Release date" />
                    <input type="text" aria-label="Title" />
                    <input type="date" aria-label="Expires" />
                </Modal>
            </>,
            { container: appRoot() }
        );
        const released = screen.getByLabelText('Release date');
        const expires = screen.getByLabelText('Expires');

        act(() => { released.focus(); });
        expect(fireEvent.keyDown(released, { key: 'Tab' })).toBe(true);
        expect(fireEvent.keyDown(released, { key: 'Tab', shiftKey: true })).toBe(true);
        act(() => { expires.focus(); });
        expect(fireEvent.keyDown(expires, { key: 'Tab' })).toBe(true);
        expect(expires).toHaveFocus();

        act(() => { screen.getByRole('button', { name: 'Page' }).focus(); });
        expect(released).toHaveFocus();
    });

    it('holds focus on its card when it has nothing to tab to', () => {
        render(
            <>
                <button type="button">Page</button>
                <Modal isOpen onClose={() => { }}>
                    <p>Working</p>
                </Modal>
            </>,
            { container: appRoot() }
        );
        const card = screen.getByRole('dialog');
        expect(card).not.toHaveAttribute('tabindex');

        act(() => { screen.getByRole('button', { name: 'Page' }).focus(); });
        expect(card).toHaveFocus();
        expect(card).toHaveAttribute('tabindex', '-1');
        expect(fireEvent.keyDown(card, { key: 'Tab' })).toBe(false);
        expect(card).toHaveFocus();
    });

    it('does not fire onClose on non-Escape keys', () => {
        const onClose = vi.fn();
        render(
            <Modal isOpen={true} onClose={onClose}>
                <p>x</p>
            </Modal>
        );
        fireEvent.keyDown(window, { key: 'Enter' });
        fireEvent.keyDown(window, { key: 'a' });
        expect(onClose).not.toHaveBeenCalled();
    });

    it('applies the zIndex class to the overlay', () => {
        const { container } = render(
            <Modal isOpen={true} onClose={() => { }} zIndex="z-[210]">
                <p>x</p>
            </Modal>
        );
        const overlay = container.firstChild as HTMLElement;
        expect(overlay.className).toContain('z-[210]');
    });

    it('defaults zIndex to z-[200]', () => {
        const { container } = render(
            <Modal isOpen={true} onClose={() => { }}>
                <p>x</p>
            </Modal>
        );
        const overlay = container.firstChild as HTMLElement;
        expect(overlay.className).toContain('z-[200]');
    });
});

describe('ModalHeader', () => {
    it('renders title and subtitle', () => {
        render(<ModalHeader title="My Title" subtitle="My subtitle" onClose={() => { }} />);
        expect(screen.getByText('My Title')).toBeInTheDocument();
        expect(screen.getByText('My subtitle')).toBeInTheDocument();
    });

    it('fires onClose when close button clicked', () => {
        const onClose = vi.fn();
        render(<ModalHeader title="x" onClose={onClose} />);
        fireEvent.click(screen.getByLabelText('Close'));
        expect(onClose).toHaveBeenCalledOnce();
    });

    it('disables close button when closeDisabled is true', () => {
        render(<ModalHeader title="x" onClose={() => { }} closeDisabled />);
        expect(screen.getByLabelText('Close')).toBeDisabled();
    });

    it('renders tabs when provided', () => {
        render(<ModalHeader title="x" onClose={() => { }} tabs={<span>Tab A</span>} />);
        expect(screen.getByText('Tab A')).toBeInTheDocument();
    });
});

describe('ModalBody / ModalFooter', () => {
    it('ModalBody renders children', () => {
        render(<ModalBody>content</ModalBody>);
        expect(screen.getByText('content')).toBeInTheDocument();
    });

    it('ModalFooter renders children', () => {
        render(<ModalFooter>actions</ModalFooter>);
        expect(screen.getByText('actions')).toBeInTheDocument();
    });
});
