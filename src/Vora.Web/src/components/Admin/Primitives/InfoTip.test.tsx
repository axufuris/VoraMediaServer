import { afterEach, describe, expect, it, vi } from 'vitest';
import { act, fireEvent, render, screen } from '@testing-library/react';
import InfoTip from './InfoTip';
import { Modal } from '../../Common/Modal';

const button = () => screen.getByRole('button', { name: 'About Port' });
const box = () => screen.queryByRole('tooltip');

describe('InfoTip', () => {
    afterEach(() => vi.useRealTimers());

    it('opens under the mouse and closes shortly after it leaves', () => {
        vi.useFakeTimers();
        render(<InfoTip label="Port">Usually 587.</InfoTip>);
        expect(box()).toBeNull();

        fireEvent.pointerEnter(button(), { pointerType: 'mouse' });
        expect(box()).toHaveTextContent('Usually 587.');
        expect(button()).toHaveAccessibleDescription('Usually 587.');

        fireEvent.pointerLeave(button(), { pointerType: 'mouse' });
        expect(box()).not.toBeNull();
        act(() => { vi.advanceTimersByTime(200); });
        expect(box()).toBeNull();
    });

    it('stays open while the mouse moves onto the box', () => {
        vi.useFakeTimers();
        render(<InfoTip label="Port">Usually 587.</InfoTip>);
        fireEvent.pointerEnter(button(), { pointerType: 'mouse' });
        fireEvent.pointerLeave(button(), { pointerType: 'mouse' });
        fireEvent.pointerEnter(screen.getByRole('tooltip'), { pointerType: 'mouse' });
        act(() => { vi.advanceTimersByTime(500); });
        expect(box()).not.toBeNull();
    });

    it('opens on a click or tap, and closes on the next one or on one elsewhere', () => {
        render(<InfoTip label="Port">Usually 587.</InfoTip>);
        fireEvent.click(button());
        expect(box()).not.toBeNull();
        fireEvent.click(button());
        expect(box()).toBeNull();

        fireEvent.click(button());
        fireEvent.pointerDown(document.body);
        expect(box()).toBeNull();
    });

    it('does not submit the form it sits in', () => {
        const onSubmit = vi.fn();
        render(<form onSubmit={onSubmit}><InfoTip label="Port">Usually 587.</InfoTip></form>);
        fireEvent.click(button());
        expect(onSubmit).not.toHaveBeenCalled();
    });

    it('takes Escape for itself, so the dialog under it stays open', () => {
        const onClose = vi.fn();
        render(<Modal isOpen onClose={onClose}><InfoTip label="Port">Usually 587.</InfoTip></Modal>);
        fireEvent.click(button());
        fireEvent.keyDown(button(), { key: 'Escape' });
        expect(box()).toBeNull();
        expect(onClose).not.toHaveBeenCalled();

        fireEvent.keyDown(button(), { key: 'Escape' });
        expect(onClose).toHaveBeenCalledTimes(1);
    });
});
