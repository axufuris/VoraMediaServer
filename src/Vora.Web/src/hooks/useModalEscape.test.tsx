import { afterEach, describe, expect, it, vi } from 'vitest';
import { act, cleanup, fireEvent, render, screen } from '@testing-library/react';
import { useState } from 'react';
import { Modal } from '../components/Common/Modal';
import MediaInfoDialog from '../components/Media/MediaInfoDialog';
import GuideProgramModal from '../components/Iptv/GuideProgramModal';
import type { IptvChannelVM } from '../api/Iptv/iptvAdminService';
import type { IptvProgramDto } from '../api/Iptv/iptvClientService';
import { appRoot } from '../test/appRoot';

const channel = { id: 'c1', name: 'News' } as IptvChannelVM;
const program = { id: 'p1', title: 'Late News', startTime: '2026-12-29T22:00:00Z', endTime: '2026-12-29T23:00:00Z' } as IptvProgramDto;

const pressEscape = () => {
    const event = new KeyboardEvent('keydown', { key: 'Escape', bubbles: true, cancelable: true });
    act(() => { window.dispatchEvent(event); });
    return event;
};

afterEach(() => {
    cleanup();
    document.body.innerHTML = '';
});

describe('the open-modal stack', () => {
    it('lets a modal inside the full player answer Escape when a page modal opened under the player after it', () => {
        const player = document.createElement('div');
        player.setAttribute('data-vora-full-player', '');
        document.body.appendChild(player);
        const insidePlayer = vi.fn();
        const underPlayer = vi.fn();
        const saveStation = render(
            <Modal isOpen onClose={insidePlayer}>
                <p>Save station</p>
            </Modal>,
            { container: player }
        );
        render(
            <Modal isOpen onClose={underPlayer}>
                <p>Edit metadata</p>
            </Modal>
        );

        const event = pressEscape();
        expect(insidePlayer).toHaveBeenCalledOnce();
        expect(underPlayer).not.toHaveBeenCalled();
        expect(event.defaultPrevented).toBe(true);

        saveStation.unmount();
        expect(pressEscape().defaultPrevented).toBe(false);
        expect(underPlayer).not.toHaveBeenCalled();

        player.remove();
        pressEscape();
        expect(underPlayer).toHaveBeenCalledOnce();
    });

    it('puts a modal opened inside another in the same commit above it', () => {
        const outer = vi.fn();
        const inner = vi.fn();
        render(
            <Modal isOpen onClose={outer}>
                <p>Edit library</p>
                <Modal isOpen onClose={inner} zIndex="z-[210]">
                    <p>Pick a folder</p>
                </Modal>
            </Modal>
        );

        pressEscape();
        expect(inner).toHaveBeenCalledOnce();
        expect(outer).not.toHaveBeenCalled();
    });

    it('closes a nested pair opened in one commit from the inside out', () => {
        function Nested() {
            const [outerOpen, setOuterOpen] = useState(true);
            const [innerOpen, setInnerOpen] = useState(true);
            return (
                <Modal isOpen={outerOpen} onClose={() => setOuterOpen(false)}>
                    <p>Edit library</p>
                    <Modal isOpen={innerOpen} onClose={() => setInnerOpen(false)} zIndex="z-[210]">
                        <p>Pick a folder</p>
                    </Modal>
                </Modal>
            );
        }
        render(<Nested />);

        pressEscape();
        expect(screen.queryByText('Pick a folder')).toBeNull();
        expect(screen.getByText('Edit library')).toBeInTheDocument();

        pressEscape();
        expect(screen.queryByText('Edit library')).toBeNull();
    });

    it('closes one modal per Escape press, claiming the held repeats without closing the one under it', () => {
        function Nested() {
            const [outerOpen, setOuterOpen] = useState(true);
            const [innerOpen, setInnerOpen] = useState(true);
            return (
                <Modal isOpen={outerOpen} onClose={() => setOuterOpen(false)}>
                    <p>Edit library</p>
                    <Modal isOpen={innerOpen} onClose={() => setInnerOpen(false)} zIndex="z-[210]">
                        <p>Pick a folder</p>
                    </Modal>
                </Modal>
            );
        }
        render(<Nested />);
        const hold = () => {
            const event = new KeyboardEvent('keydown', { key: 'Escape', repeat: true, bubbles: true, cancelable: true });
            act(() => { window.dispatchEvent(event); });
            return event;
        };

        expect(hold().defaultPrevented).toBe(true);
        expect(screen.getByText('Pick a folder')).toBeInTheDocument();

        pressEscape();
        expect(screen.queryByText('Pick a folder')).toBeNull();
        expect(hold().defaultPrevented).toBe(true);
        expect(hold().defaultPrevented).toBe(true);
        expect(screen.getByText('Edit library')).toBeInTheDocument();

        pressEscape();
        expect(screen.queryByText('Edit library')).toBeNull();
    });

    it('keeps Tab inside the top modal only, for Modal, Media info and the guide programme dialog', () => {
        const tab = (shiftKey = false) => {
            const event = new KeyboardEvent('keydown', { key: 'Tab', shiftKey, bubbles: true, cancelable: true });
            act(() => { window.dispatchEvent(event); });
            return event;
        };
        const page = render(<button type="button">Page</button>, { container: appRoot() });
        const pageButton = screen.getByRole('button', { name: 'Page' });
        const modal = render(
            <Modal isOpen onClose={vi.fn()}>
                <button type="button">Save</button>
                <button type="button">Discard</button>
            </Modal>
        );

        const save = screen.getByRole('button', { name: 'Save' });
        const discard = screen.getByRole('button', { name: 'Discard' });
        act(() => { pageButton.focus(); });
        expect(save).toHaveFocus();
        expect(tab().defaultPrevented).toBe(false);
        act(() => { discard.focus(); });
        expect(tab().defaultPrevented).toBe(true);
        expect(save).toHaveFocus();
        expect(tab(true).defaultPrevented).toBe(true);
        expect(discard).toHaveFocus();

        const info = render(<MediaInfoDialog parts={[]} placement="fixed" onClose={vi.fn()} />);
        const infoDialog = screen.getByRole('dialog', { name: 'Media info' });
        pageButton.focus();
        tab();
        expect(infoDialog).toContainElement(document.activeElement as HTMLElement);
        tab(true);
        expect(infoDialog).toContainElement(document.activeElement as HTMLElement);
        info.unmount();

        const guide = render(
            <GuideProgramModal
                channel={channel} program={program} canRecord={false} formatTimeRange={() => '22:00'}
                onPlay={vi.fn()} onRecordEpisode={vi.fn()} onRecordSeries={vi.fn()} onCancel={vi.fn()}
            />
        );
        const guideDialog = screen.getByRole('dialog', { name: 'Late News' });
        pageButton.focus();
        tab();
        expect(guideDialog).toContainElement(document.activeElement as HTMLElement);
        for (let i = 0; i < 4; i++) {
            tab();
            expect(guideDialog).toContainElement(document.activeElement as HTMLElement);
        }
        guide.unmount();
        modal.unmount();
        page.unmount();
    });

    it('closes the guide programme dialog opened over a page modal first, and claims the key', () => {
        const pageModal = vi.fn();
        const onCancel = vi.fn();
        render(
            <Modal isOpen onClose={pageModal}>
                <p>Search</p>
            </Modal>
        );
        render(
            <GuideProgramModal
                channel={channel} program={program} canRecord={false} formatTimeRange={() => '22:00'}
                onPlay={vi.fn()} onRecordEpisode={vi.fn()} onRecordSeries={vi.fn()} onCancel={onCancel}
            />
        );

        const event = pressEscape();
        expect(onCancel).toHaveBeenCalledOnce();
        expect(pageModal).not.toHaveBeenCalled();
        expect(event.defaultPrevented).toBe(true);
    });

    it('closes the guide programme dialog on Escape from one of its buttons', () => {
        const onCancel = vi.fn();
        render(
            <GuideProgramModal
                channel={channel} program={program} canRecord={false} formatTimeRange={() => '22:00'}
                onPlay={vi.fn()} onRecordEpisode={vi.fn()} onRecordSeries={vi.fn()} onCancel={onCancel}
            />
        );

        fireEvent.keyDown(screen.getByRole('button', { name: 'Play channel' }), { key: 'Escape' });
        expect(onCancel).toHaveBeenCalledOnce();
    });

    it('closes a modal opened over Media info before Media info, then Media info', () => {
        const info = vi.fn();
        const fixMatch = vi.fn();
        render(<MediaInfoDialog parts={[]} placement="fixed" onClose={info} />);
        const over = render(
            <Modal isOpen onClose={fixMatch}>
                <p>Fix match</p>
            </Modal>
        );

        pressEscape();
        expect(fixMatch).toHaveBeenCalledOnce();
        expect(info).not.toHaveBeenCalled();

        over.unmount();
        pressEscape();
        expect(info).toHaveBeenCalledOnce();
    });

    it('closes Media info opened over a page modal, not the modal', () => {
        const pageModal = vi.fn();
        const info = vi.fn();
        render(
            <Modal isOpen onClose={pageModal}>
                <p>Edit metadata</p>
            </Modal>
        );
        render(<MediaInfoDialog parts={[]} placement="fixed" onClose={info} />);

        pressEscape();
        expect(info).toHaveBeenCalledOnce();
        expect(pageModal).not.toHaveBeenCalled();
    });
});
