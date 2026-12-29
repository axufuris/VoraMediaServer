import { afterEach, describe, expect, it } from 'vitest';
import { act, cleanup, fireEvent, render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { useRef, useState } from 'react';
import { focusOriginOf, returnFocusTo, useFocusReturn, useFocusTrap } from './useModalFocus';
import { useModalEscape } from './useModalEscape';

function Panel({ open, onShut }: { open: boolean; onShut: () => void }) {
    useFocusReturn(open);
    return open ? <button type="button" autoFocus onClick={onShut}>Inside</button> : null;
}

function Page() {
    const [open, setOpen] = useState(false);
    return (
        <>
            <button type="button" onClick={() => setOpen(true)}>Open</button>
            <button type="button" onClick={() => setOpen(true)}>Open again</button>
            <Panel open={open} onShut={() => setOpen(false)} />
        </>
    );
}

afterEach(() => {
    cleanup();
    document.body.innerHTML = '';
});

describe('useFocusReturn', () => {
    it('follows its open argument, giving focus back to the control that began each opening', async () => {
        render(<Page />);
        const open = screen.getByRole('button', { name: 'Open' });
        const openAgain = screen.getByRole('button', { name: 'Open again' });

        await userEvent.click(open);
        expect(screen.getByRole('button', { name: 'Inside' })).toHaveFocus();
        await userEvent.click(screen.getByRole('button', { name: 'Inside' }));
        expect(open).toHaveFocus();

        await userEvent.click(openAgain);
        expect(screen.getByRole('button', { name: 'Inside' })).toHaveFocus();
        await userEvent.click(screen.getByRole('button', { name: 'Inside' }));
        expect(openAgain).toHaveFocus();
    });
});

function TrappedCard({ id }: { id: string }) {
    const cardRef = useRef<HTMLDivElement>(null);
    useModalEscape(cardRef, true, () => { });
    useFocusTrap(cardRef, true);
    return (
        <div ref={cardRef} role="dialog" aria-modal="true" aria-label={id}>
            <button type="button">{`${id} first`}</button>
            <button type="button">{`${id} last`}</button>
        </div>
    );
}

describe('useFocusTrap', () => {
    it('pulls focus that strays to the page behind back into the top modal', () => {
        render(
            <>
                <button type="button">Page</button>
                <TrappedCard id="Card" />
            </>
        );

        act(() => { screen.getByRole('button', { name: 'Page' }).focus(); });
        expect(screen.getByRole('button', { name: 'Card first' })).toHaveFocus();

        act(() => { screen.getByRole('button', { name: 'Card last' }).focus(); });
        expect(fireEvent.keyDown(screen.getByRole('button', { name: 'Card last' }), { key: 'Tab', shiftKey: true })).toBe(true);
        act(() => { screen.getByRole('button', { name: 'Page' }).focus(); });
        expect(screen.getByRole('button', { name: 'Card last' })).toHaveFocus();
    });

    it('leaves focus in another modal over it, and never pulls focus down into a modal under another', () => {
        render(
            <>
                <TrappedCard id="Lower" />
                <div role="dialog" aria-modal="true" aria-label="Dialog"><button type="button">Dialog button</button></div>
            </>
        );

        act(() => { screen.getByRole('button', { name: 'Dialog button' }).focus(); });
        expect(screen.getByRole('button', { name: 'Dialog button' })).toHaveFocus();
    });

    it('lets a modal under a full-size player give focus up to the player', () => {
        render(
            <>
                <TrappedCard id="Card" />
                <div data-vora-full-player=""><button type="button">Play</button></div>
            </>
        );

        act(() => { screen.getByRole('button', { name: 'Play' }).focus(); });
        expect(screen.getByRole('button', { name: 'Play' })).toHaveFocus();
    });
});

describe('returnFocusTo', () => {
    it('falls back to the nearest focusable layer the opener sat in once the opener is gone, skipping inert ones', () => {
        document.body.innerHTML = `
            <div id="page" tabindex="-1">
                <div id="player" tabindex="-1">
                    <div><button id="record">Record</button></div>
                </div>
            </div>`;
        const record = document.getElementById('record');
        const origin = focusOriginOf(record);
        record?.remove();

        returnFocusTo(origin);
        expect(document.getElementById('player')).toHaveFocus();

        document.getElementById('player')?.blur();
        document.getElementById('player')?.setAttribute('inert', '');
        returnFocusTo(origin);
        expect(document.getElementById('page')).toHaveFocus();
    });

    it('goes on to the nearest layer that takes focus when the opener is still there but disabled', () => {
        document.body.innerHTML = `
            <div id="page" tabindex="-1">
                <div><button id="save" disabled>Save</button></div>
            </div>`;
        const origin = focusOriginOf(document.getElementById('save'));

        returnFocusTo(origin);
        expect(document.getElementById('page')).toHaveFocus();
    });

    it('leaves focus where it is when something else already has it', () => {
        document.body.innerHTML = '<button id="opener">Opener</button><input id="next" />';
        const origin = focusOriginOf(document.getElementById('opener'));
        document.getElementById('next')?.focus();

        returnFocusTo(origin);
        expect(document.getElementById('next')).toHaveFocus();
    });
});
