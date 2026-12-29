import { afterEach, describe, expect, it } from 'vitest';
import { cleanup, render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { useState } from 'react';
import { focusOriginOf, returnFocusTo, useFocusReturn } from './useModalFocus';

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

    it('leaves focus where it is when something else already has it', () => {
        document.body.innerHTML = '<button id="opener">Opener</button><input id="next" />';
        const origin = focusOriginOf(document.getElementById('opener'));
        document.getElementById('next')?.focus();

        returnFocusTo(origin);
        expect(document.getElementById('next')).toHaveFocus();
    });
});
