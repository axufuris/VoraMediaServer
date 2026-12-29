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
