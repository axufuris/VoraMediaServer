import { afterEach, describe, expect, it } from 'vitest';
import { focusStrayedToPlayer, isUnderFullPlayer, modalAbovePlayer } from './playerLayer';

function add(parent: Element, attribute?: string): HTMLDivElement {
    const element = document.createElement('div');
    if (attribute === 'modal') element.setAttribute('aria-modal', 'true');
    else if (attribute) element.setAttribute(attribute, '');
    parent.appendChild(element);
    return element;
}

afterEach(() => {
    document.body.innerHTML = '';
});

describe('modalAbovePlayer', () => {
    it('is false with no modal on the page', () => {
        add(document.body, 'data-vora-full-player');
        expect(modalAbovePlayer()).toBe(false);
    });

    it('counts any modal while no full-size player is showing', () => {
        add(document.body, 'modal');
        expect(modalAbovePlayer()).toBe(true);
    });

    it('leaves out a page modal under a full-size player', () => {
        add(document.body, 'modal');
        add(document.body, 'data-vora-full-player');
        expect(modalAbovePlayer()).toBe(false);
    });

    it('counts a dialog of the player, inside its root', () => {
        add(document.body, 'modal');
        add(add(document.body, 'data-vora-full-player'), 'modal');
        expect(modalAbovePlayer()).toBe(true);
    });

    it('counts a dialog marked to sit over the player', () => {
        add(document.body, 'data-vora-full-player');
        add(add(document.body, 'data-vora-over-player'), 'modal');
        expect(modalAbovePlayer()).toBe(true);
    });
});

describe('isUnderFullPlayer', () => {
    it('is true only for an element outside a full-size player that is showing', () => {
        const page = add(document.body);
        expect(isUnderFullPlayer(page)).toBe(false);

        const player = add(document.body, 'data-vora-full-player');
        expect(isUnderFullPlayer(page)).toBe(true);
        expect(isUnderFullPlayer(add(player))).toBe(false);
        expect(isUnderFullPlayer(add(document.body, 'data-vora-over-player'))).toBe(false);
    });
});

describe('focusStrayedToPlayer', () => {
    it('is true for no focus, the page body, or anything in a player, full size or minimised', () => {
        expect(focusStrayedToPlayer(null)).toBe(true);
        expect(focusStrayedToPlayer(document.body)).toBe(true);
        expect(focusStrayedToPlayer(add(add(document.body, 'data-vora-player')))).toBe(true);
        expect(focusStrayedToPlayer(add(document.body, 'data-vora-full-player'))).toBe(true);
    });

    it('is false for an element of the page or of a modal', () => {
        expect(focusStrayedToPlayer(add(document.body))).toBe(false);
        expect(focusStrayedToPlayer(add(document.body, 'modal'))).toBe(false);
    });
});
