import { afterEach, describe, expect, it } from 'vitest';
import { focusIsInOtherModal, keepTabInside, tabbablesIn } from './focusTrap';

const build = (html: string): HTMLElement => {
    const root = document.createElement('div');
    root.innerHTML = html;
    document.body.appendChild(root);
    return root;
};

const tab = (shiftKey = false): KeyboardEvent => new KeyboardEvent('keydown', { key: 'Tab', shiftKey, cancelable: true });

afterEach(() => { document.body.innerHTML = ''; });

describe('focusTrap', () => {
    it('lists the tabbable controls in page order, leaving out disabled, inert and tabindex -1 ones', () => {
        const root = build(`
            <button id="b1">One</button>
            <input id="i1" />
            <button disabled>Off</button>
            <div inert><button>Inert</button></div>
            <span tabindex="-1">Skipped</span>
            <select id="s1"><option>A</option></select>
            <div tabindex="0" id="d1">Card</div>
            <input type="hidden" />
        `);

        expect(tabbablesIn(root).map(element => element.id)).toEqual(['b1', 'i1', 's1', 'd1']);
    });

    it('wraps Tab from the last control to the first and Shift+Tab from the first to the last, claiming the key', () => {
        const root = build('<button id="a">A</button><button id="b">B</button>');
        const [a, b] = tabbablesIn(root);

        b.focus();
        const forward = tab();
        keepTabInside(root, forward);
        expect(forward.defaultPrevented).toBe(true);
        expect(a).toHaveFocus();

        const back = tab(true);
        keepTabInside(root, back);
        expect(b).toHaveFocus();
    });

    it('brings focus in from outside, to the first control on Tab and the last on Shift+Tab', () => {
        const outside = build('<button>Outside</button>').firstElementChild as HTMLElement;
        const root = build('<button id="a">A</button><button id="b">B</button>');

        outside.focus();
        keepTabInside(root, tab());
        expect(document.getElementById('a')).toHaveFocus();

        outside.focus();
        keepTabInside(root, tab(true));
        expect(document.getElementById('b')).toHaveFocus();
    });

    it('leaves other keys and a Tab someone already claimed alone', () => {
        const root = build('<button id="a">A</button><button id="b">B</button>');
        document.getElementById('b')?.focus();

        const enter = new KeyboardEvent('keydown', { key: 'Enter', cancelable: true });
        keepTabInside(root, enter);
        expect(enter.defaultPrevented).toBe(false);

        const claimed = tab();
        claimed.preventDefault();
        keepTabInside(root, claimed);
        expect(document.getElementById('b')).toHaveFocus();
    });

    it('leaves out controls that are not drawn: hidden, display none, visibility hidden, inside a closed details or disabled with a tabindex', () => {
        const root = build(`
            <button id="shown">Shown</button>
            <div hidden><button>Hidden</button></div>
            <div style="display: none"><button>Not displayed</button></div>
            <button style="visibility: hidden">Invisible</button>
            <details><summary id="closed-summary">More</summary><button>Folded away</button></details>
            <details open><summary id="open-summary">Less</summary><button id="unfolded">Unfolded</button></details>
            <button disabled tabindex="0">Disabled</button>
            <fieldset disabled><input tabindex="0" /></fieldset>
        `);

        expect(tabbablesIn(root).map(element => element.id)).toEqual(['shown', 'closed-summary', 'open-summary', 'unfolded']);
    });

    it('puts positive tabindex controls first, lowest first, then the rest in page order', () => {
        const root = build(`
            <button id="plain-1">Plain</button>
            <button id="two" tabindex="2">Two</button>
            <button id="plain-2">Plain</button>
            <button id="one" tabindex="1">One</button>
            <button id="two-again" tabindex="2">Two again</button>
        `);

        expect(tabbablesIn(root).map(element => element.id)).toEqual(['one', 'two', 'two-again', 'plain-1', 'plain-2']);
    });

    it('counts a radio group as one stop, the checked radio or else the first, and plays media with controls', () => {
        const root = build(`
            <input type="radio" name="size" id="small" />
            <input type="radio" name="size" id="large" checked />
            <input type="radio" name="speed" id="slow" />
            <input type="radio" name="speed" id="fast" />
            <input type="radio" id="loose" />
            <video id="clip" controls></video>
            <audio id="song"></audio>
        `);

        expect(tabbablesIn(root).map(element => element.id)).toEqual(['large', 'slow', 'loose', 'clip']);
    });

    it('moves on from a radio of a group as from the group, and never stops on a focus sentinel', () => {
        const root = build(`
            <input type="radio" name="size" id="small" checked />
            <input type="radio" name="size" id="large" />
            <span tabindex="0" data-focus-sentinel=""></span>
            <button id="after">After</button>
        `);

        document.getElementById('large')?.focus();
        keepTabInside(root, tab());
        expect(document.getElementById('after')).toHaveFocus();
        keepTabInside(root, tab());
        expect(document.getElementById('small')).toHaveFocus();
    });

    it('tells when focus sits in another modal that does not hold this one', () => {
        const root = build('<button>Mine</button>');
        root.setAttribute('aria-modal', 'true');
        const other = build('<button>Theirs</button>');
        other.setAttribute('aria-modal', 'true');

        (root.firstElementChild as HTMLElement).focus();
        expect(focusIsInOtherModal(root)).toBe(false);
        (other.firstElementChild as HTMLElement).focus();
        expect(focusIsInOtherModal(root)).toBe(true);
    });
});
