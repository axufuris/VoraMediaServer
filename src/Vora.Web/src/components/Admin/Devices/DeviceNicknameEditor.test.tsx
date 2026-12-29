import { describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen } from '@testing-library/react';
import DeviceNicknameEditor from './DeviceNicknameEditor';
import { Modal } from '../../Common/Modal';

describe('DeviceNicknameEditor', () => {
    it('cancels on Escape and claims the key, so a modal around it stays open', () => {
        const onCancel = vi.fn();
        const closeModal = vi.fn();
        render(
            <Modal isOpen onClose={closeModal}>
                <DeviceNicknameEditor label="Living room TV" initial="" onSave={vi.fn(() => Promise.resolve())} onCancel={onCancel} />
            </Modal>
        );
        const field = screen.getByLabelText('Nickname for Living room TV');

        const notClaimed = fireEvent.keyDown(field, { key: 'Escape' });

        expect(notClaimed).toBe(false);
        expect(onCancel).toHaveBeenCalledOnce();
        expect(closeModal).not.toHaveBeenCalled();
    });

    it('claims a held Escape and cancels nothing, so the modal around it stays open too', () => {
        const onCancel = vi.fn();
        const closeModal = vi.fn();
        render(
            <Modal isOpen onClose={closeModal}>
                <DeviceNicknameEditor label="Living room TV" initial="" onSave={vi.fn(() => Promise.resolve())} onCancel={onCancel} />
            </Modal>
        );

        const notClaimed = fireEvent.keyDown(screen.getByLabelText('Nickname for Living room TV'), { key: 'Escape', repeat: true });

        expect(notClaimed).toBe(false);
        expect(onCancel).not.toHaveBeenCalled();
        expect(closeModal).not.toHaveBeenCalled();
    });

    it('leaves other keys alone', () => {
        const onCancel = vi.fn();
        render(<DeviceNicknameEditor label="Phone" initial="" onSave={vi.fn(() => Promise.resolve())} onCancel={onCancel} />);

        const notClaimed = fireEvent.keyDown(screen.getByLabelText('Nickname for Phone'), { key: 'a' });

        expect(notClaimed).toBe(true);
        expect(onCancel).not.toHaveBeenCalled();
    });
});
