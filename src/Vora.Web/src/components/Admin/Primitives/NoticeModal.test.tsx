import { afterEach, describe, expect, it, vi } from 'vitest';
import { act, cleanup, fireEvent, render, screen } from '@testing-library/react';
import { Modal } from '../../Common/Modal';
import { appRoot } from '../../../test/appRoot';
import { useNoticeModal } from './NoticeModal';

function SettingsModal({ onClose }: { onClose: () => void }) {
    const { noticeModal, showModal } = useNoticeModal();
    return (
        <>
            <Modal isOpen onClose={onClose}>
                <button type="button" onClick={() => showModal('Saved', 'The settings were saved.')}>Save</button>
            </Modal>
            {noticeModal}
        </>
    );
}

afterEach(() => cleanup());

describe('useNoticeModal', () => {
    it('opens over a page modal as a modal of the stack: it keeps focus, and Escape closes the notice before the modal', () => {
        const closeModal = vi.fn();
        render(<SettingsModal onClose={closeModal} />, { container: appRoot() });

        fireEvent.click(screen.getByRole('button', { name: 'Save' }));
        const notice = screen.getByRole('dialog', { name: 'Saved' });
        expect(notice).toHaveAttribute('aria-modal', 'true');
        const ok = screen.getByRole('button', { name: 'OK' });
        act(() => { ok.focus(); });
        expect(ok).toHaveFocus();
        act(() => { screen.getByRole('button', { name: 'Save' }).focus(); });
        expect(ok).toHaveFocus();

        act(() => { fireEvent.keyDown(window, { key: 'Escape' }); });
        expect(screen.queryByRole('dialog', { name: 'Saved' })).not.toBeInTheDocument();
        expect(closeModal).not.toHaveBeenCalled();

        act(() => { fireEvent.keyDown(window, { key: 'Escape' }); });
        expect(closeModal).toHaveBeenCalledOnce();
    });
});
