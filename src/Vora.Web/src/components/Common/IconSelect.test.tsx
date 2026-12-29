import { describe, expect, it, vi } from 'vitest';
import { act, fireEvent, render, screen } from '@testing-library/react';
import IconSelect from './IconSelect';
import { Modal } from './Modal';

const options = [
    { value: 'film', label: 'Film' },
    { value: 'music', label: 'Music' },
];

const pressEscape = (repeat = false) => {
    const event = new KeyboardEvent('keydown', { key: 'Escape', repeat, bubbles: true, cancelable: true });
    act(() => { document.body.dispatchEvent(event); });
    return event;
};

describe('IconSelect', () => {
    it('closes its list on Escape and claims the key, so the modal around it stays open', () => {
        const closeModal = vi.fn();
        render(
            <Modal isOpen onClose={closeModal}>
                <IconSelect value="film" options={options} onChange={vi.fn()} />
            </Modal>
        );
        fireEvent.click(screen.getByRole('button', { name: 'Film' }));
        expect(screen.getByText('Music')).toBeInTheDocument();

        const event = pressEscape();

        expect(event.defaultPrevented).toBe(true);
        expect(screen.queryByText('Music')).toBeNull();
        expect(closeModal).not.toHaveBeenCalled();

        pressEscape();
        expect(closeModal).toHaveBeenCalledOnce();
    });

    it('claims a held Escape and closes nothing, neither its list nor the modal around it', () => {
        const closeModal = vi.fn();
        render(
            <Modal isOpen onClose={closeModal}>
                <IconSelect value="film" options={options} onChange={vi.fn()} />
            </Modal>
        );
        fireEvent.click(screen.getByRole('button', { name: 'Film' }));

        expect(pressEscape(true).defaultPrevented).toBe(true);

        expect(screen.getByText('Music')).toBeInTheDocument();
        expect(closeModal).not.toHaveBeenCalled();
    });

    it('leaves its list open for an Escape something else already claimed', () => {
        const claim = (e: KeyboardEvent) => { if (e.key === 'Escape') e.preventDefault(); };
        window.addEventListener('keydown', claim, true);
        render(<IconSelect value="film" options={options} onChange={vi.fn()} />);
        fireEvent.click(screen.getByRole('button', { name: 'Film' }));

        pressEscape();
        window.removeEventListener('keydown', claim, true);

        expect(screen.getByText('Music')).toBeInTheDocument();
    });
});
