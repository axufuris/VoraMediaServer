import { afterEach, describe, expect, it } from 'vitest';
import { act, cleanup, fireEvent, render, screen } from '@testing-library/react';
import { useState } from 'react';
import { Modal } from '../components/Common/Modal';
import { PlayerCoversPageContext } from '../contexts/playerCover';

function Page() {
    const [full, setFull] = useState(false);
    const [nameShown, setNameShown] = useState(true);
    return (
        <PlayerCoversPageContext.Provider value={full}>
            <button type="button" onClick={() => setFull(true)}>Expand</button>
            <button type="button" onClick={() => setFull(false)}>Minimize</button>
            <button type="button" onClick={() => setNameShown(false)}>Drop name</button>
            <button type="button">Elsewhere</button>
            <Modal isOpen onClose={() => { }}>
                {nameShown && <input aria-label="Name" />}
            </Modal>
            <div data-vora-player="" data-vora-full-player={full ? '' : undefined}>
                <button type="button">Play</button>
            </div>
        </PlayerCoversPageContext.Provider>
    );
}

const click = (name: string) => act(() => { fireEvent.click(screen.getByRole('button', { name })); });
const focusPlayer = () => screen.getByRole('button', { name: 'Play' }).focus();

afterEach(() => cleanup());

describe('useInertUnderFullPlayer', () => {
    it('gives focus back to the control the modal last had once the player is minimised', () => {
        render(<Page />);
        const name = screen.getByLabelText('Name');
        name.focus();

        click('Expand');
        expect(screen.getByRole('dialog', { hidden: true }).parentElement).toHaveAttribute('inert');
        focusPlayer();
        click('Minimize');

        expect(name).toHaveFocus();
    });

    it('takes focus from the page body back into the modal', () => {
        render(<Page />);
        const name = screen.getByLabelText('Name');
        name.focus();

        click('Expand');
        name.blur();
        click('Minimize');

        expect(name).toHaveFocus();
    });

    it('focuses the modal card when the control it last had is gone', () => {
        render(<Page />);
        screen.getByLabelText('Name').focus();

        click('Expand');
        click('Drop name');
        focusPlayer();
        click('Minimize');

        expect(screen.getByRole('dialog')).toHaveFocus();
    });

    it('takes back the tabindex it gave the modal card once focus leaves the card', () => {
        render(<Page />);

        click('Expand');
        focusPlayer();
        click('Minimize');
        const card = screen.getByRole('dialog');
        expect(card).toHaveFocus();
        expect(card).toHaveAttribute('tabindex', '-1');

        screen.getByRole('button', { name: 'Elsewhere' }).focus();
        expect(card).not.toHaveAttribute('tabindex');
    });

    it('focuses the modal card when nothing in it had focus', () => {
        render(<Page />);

        click('Expand');
        focusPlayer();
        click('Minimize');

        expect(screen.getByRole('dialog')).toHaveFocus();
    });

    it('leaves focus on the page where the viewer moved it while the player was full size', () => {
        render(<Page />);
        screen.getByLabelText('Name').focus();

        click('Expand');
        const elsewhere = screen.getByRole('button', { name: 'Elsewhere' });
        elsewhere.focus();
        click('Minimize');

        expect(elsewhere).toHaveFocus();
    });
});
