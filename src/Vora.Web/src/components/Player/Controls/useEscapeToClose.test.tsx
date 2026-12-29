import { describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen } from '@testing-library/react';
import { useEscapeToClose } from './useEscapeToClose';

function Harness({ enabled = true, onClose, modal = false }: { enabled?: boolean; onClose: () => void; modal?: boolean }) {
    useEscapeToClose(enabled, onClose);
    return (
        <div>
            <input aria-label="Search channels" />
            <button type="button">Play</button>
            {modal && <div role="dialog" aria-modal="true">Record</div>}
        </div>
    );
}

describe('useEscapeToClose', () => {
    it('closes on Escape', () => {
        const onClose = vi.fn();
        render(<Harness onClose={onClose} />);
        fireEvent.keyDown(window, { key: 'Escape' });
        expect(onClose).toHaveBeenCalledTimes(1);
    });

    it('closes on Escape while a button has focus', () => {
        const onClose = vi.fn();
        render(<Harness onClose={onClose} />);
        fireEvent.keyDown(screen.getByRole('button', { name: 'Play' }), { key: 'Escape' });
        expect(onClose).toHaveBeenCalledTimes(1);
    });

    it('ignores other keys', () => {
        const onClose = vi.fn();
        render(<Harness onClose={onClose} />);
        fireEvent.keyDown(window, { key: ' ' });
        fireEvent.keyDown(window, { key: 'Enter' });
        expect(onClose).not.toHaveBeenCalled();
    });

    it('leaves Escape to a text field', () => {
        const onClose = vi.fn();
        render(<Harness onClose={onClose} />);
        fireEvent.keyDown(screen.getByRole('textbox', { name: 'Search channels' }), { key: 'Escape' });
        expect(onClose).not.toHaveBeenCalled();
    });

    it('leaves Escape to an open modal', () => {
        const onClose = vi.fn();
        render(<Harness onClose={onClose} modal />);
        fireEvent.keyDown(window, { key: 'Escape' });
        expect(onClose).not.toHaveBeenCalled();
    });

    it('closes over a page modal left under the full-size player, and leaves Escape to one of its own or one over it', () => {
        const onClose = vi.fn();
        render(<Harness onClose={onClose} />);
        const player = document.createElement('div');
        player.setAttribute('data-vora-full-player', '');
        const pageModal = document.createElement('div');
        pageModal.setAttribute('aria-modal', 'true');
        document.body.append(pageModal, player);

        fireEvent.keyDown(window, { key: 'Escape' });
        expect(onClose).toHaveBeenCalledTimes(1);

        const ownModal = document.createElement('div');
        ownModal.setAttribute('aria-modal', 'true');
        player.appendChild(ownModal);
        fireEvent.keyDown(window, { key: 'Escape' });
        ownModal.remove();

        const overModal = document.createElement('div');
        overModal.setAttribute('aria-modal', 'true');
        overModal.setAttribute('data-vora-over-player', '');
        document.body.appendChild(overModal);
        fireEvent.keyDown(window, { key: 'Escape' });

        expect(onClose).toHaveBeenCalledTimes(1);
        overModal.remove();
        player.remove();
        pageModal.remove();
    });

    it('claims a held Escape without closing, so one press steps back one layer', () => {
        const onClose = vi.fn();
        render(<Harness onClose={onClose} />);
        expect(fireEvent.keyDown(window, { key: 'Escape', repeat: true })).toBe(false);
        expect(onClose).not.toHaveBeenCalled();
        fireEvent.keyDown(window, { key: 'Escape' });
        expect(onClose).toHaveBeenCalledTimes(1);
    });

    it('does nothing while disabled', () => {
        const onClose = vi.fn();
        render(<Harness onClose={onClose} enabled={false} />);
        fireEvent.keyDown(window, { key: 'Escape' });
        expect(onClose).not.toHaveBeenCalled();
    });
});
