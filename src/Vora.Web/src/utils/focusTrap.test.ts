import { afterEach, describe, expect, it } from 'vitest';
import { keepFocusInside, keepTabInside, layerHoldingFocusOutside, passesFocusOn, tabbablesIn } from './focusTrap';
import { appRoot } from '../test/appRoot';

const build = (html: string): HTMLElement => {
    const root = document.createElement('div');
    root.innerHTML = html;
    appRoot().appendChild(root);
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
            <button id="before">Before</button>
            <input type="radio" name="size" id="small" checked />
            <input type="radio" name="size" id="large" />
            <span tabindex="0" data-focus-sentinel=""></span>
        `);

        document.getElementById('large')?.focus();
        const event = tab();
        keepTabInside(root, event);
        expect(event.defaultPrevented).toBe(true);
        expect(document.getElementById('before')).toHaveFocus();
        keepTabInside(root, tab(true));
        expect(document.getElementById('small')).toHaveFocus();
    });

    it('leaves Tab between controls to the browser and steps in only at the ends', () => {
        const root = build('<button id="a">A</button><input id="b" /><button id="c">C</button>');
        const b = document.getElementById('b') as HTMLElement;

        b.focus();
        const forward = tab();
        keepTabInside(root, forward);
        expect(forward.defaultPrevented).toBe(false);
        expect(b).toHaveFocus();

        const back = tab(true);
        keepTabInside(root, back);
        expect(back.defaultPrevented).toBe(false);
        expect(b).toHaveFocus();

        document.getElementById('a')?.focus();
        const forwardFromFirst = tab();
        keepTabInside(root, forwardFromFirst);
        expect(forwardFromFirst.defaultPrevented).toBe(false);

        const backFromFirst = tab(true);
        keepTabInside(root, backFromFirst);
        expect(backFromFirst.defaultPrevented).toBe(true);
        expect(document.getElementById('c')).toHaveFocus();
    });

    it('leaves Tab on a date or time field to the browser, even at an end, so it moves through the field\'s parts', () => {
        const root = build('<input type="date" id="released" /><input id="title" /><input type="time" id="at" />');

        for (const [id, shiftKey] of [['released', false], ['released', true], ['at', false], ['at', true]] as const) {
            document.getElementById(id)?.focus();
            const event = tab(shiftKey);
            keepTabInside(root, event);
            expect(event.defaultPrevented).toBe(false);
            expect(document.getElementById(id)).toHaveFocus();
        }

        const other = build('<input type="datetime-local" id="when" /><input type="month" id="month" /><input type="week" id="week" /><button id="last">Last</button>');
        for (const id of ['when', 'month', 'week']) {
            document.getElementById(id)?.focus();
            const event = tab();
            keepTabInside(other, event);
            expect(event.defaultPrevented).toBe(false);
        }
    });

    it('leaves Tab to the browser when a click put focus on the modal itself, so it goes on from where the click was', () => {
        const root = build('<p>Some text</p><button id="a">A</button><button id="b">B</button>');
        root.tabIndex = -1;

        root.focus();
        const event = tab();
        keepTabInside(root, event);
        expect(event.defaultPrevented).toBe(false);
        expect(root).toHaveFocus();

        root.blur();
        expect(document.body).toHaveFocus();
        const fromBody = tab();
        keepTabInside(root, fromBody);
        expect(fromBody.defaultPrevented).toBe(false);
    });

    it('pulls focus that escapes the modal back in, to the first control, or to the last after a Shift+Tab', () => {
        build('<button id="outside">Outside</button>');
        const root = build('<button id="a">A</button><button id="b">B</button><button id="c">C</button>');
        const guard = (e: FocusEvent) => keepFocusInside(root, e);
        document.addEventListener('focusin', guard);

        document.getElementById('outside')?.focus();
        expect(document.getElementById('a')).toHaveFocus();

        document.getElementById('b')?.focus();
        keepTabInside(root, tab(true));
        document.getElementById('outside')?.focus();
        expect(document.getElementById('c')).toHaveFocus();

        document.getElementById('outside')?.focus();
        expect(document.getElementById('a')).toHaveFocus();

        document.getElementById('b')?.focus();
        expect(document.getElementById('b')).toHaveFocus();
        document.removeEventListener('focusin', guard);
    });

    it('enters a radio group with nothing checked at its last radio on Shift+Tab, and at its checked radio when there is one', () => {
        const root = build(`
            <button id="first">First</button>
            <input type="radio" name="size" id="small" />
            <input type="radio" name="size" id="medium" />
            <input type="radio" name="size" id="large" />
        `);
        const outside = build('<button>Outside</button>').firstElementChild as HTMLElement;

        document.getElementById('first')?.focus();
        keepTabInside(root, tab(true));
        expect(document.getElementById('large')).toHaveFocus();

        outside.focus();
        keepTabInside(root, tab(true));
        expect(document.getElementById('large')).toHaveFocus();

        outside.focus();
        keepTabInside(root, tab());
        expect(document.getElementById('first')).toHaveFocus();

        (document.getElementById('medium') as HTMLInputElement).checked = true;
        document.getElementById('first')?.focus();
        keepTabInside(root, tab(true));
        expect(document.getElementById('medium')).toHaveFocus();
    });

    it('wraps Shift+Tab onto a frame through the sentinel after it, leaving the key to the browser so it enters the frame from its end', () => {
        const root = build('<button id="close">Close</button><iframe id="frame" title="Video"></iframe><span tabindex="0" data-focus-sentinel="" id="after"></span>');
        const after = document.getElementById('after') as HTMLElement;
        const seen: boolean[] = [];
        after.addEventListener('focus', () => seen.push(passesFocusOn(after)));

        document.getElementById('close')?.focus();
        const back = tab(true);
        keepTabInside(root, back);

        expect(back.defaultPrevented).toBe(false);
        expect(after).toHaveFocus();
        expect(seen).toEqual([true]);
        expect(passesFocusOn(after)).toBe(false);

        document.getElementById('frame')?.focus();
        const forward = tab();
        keepTabInside(root, forward);
        expect(forward.defaultPrevented).toBe(true);
        expect(document.getElementById('close')).toHaveFocus();
    });

    it('names the dialog or modal layer outside this one that focus sits in', () => {
        const root = build('<button>Mine</button>');
        root.setAttribute('aria-modal', 'true');
        const other = build('<button>Theirs</button>');
        other.setAttribute('aria-modal', 'true');
        const palette = build('<input aria-label="Search" />');
        palette.setAttribute('role', 'dialog');
        const page = build('<button>Page</button>');

        (root.firstElementChild as HTMLElement).focus();
        expect(layerHoldingFocusOutside(root)).toBeNull();
        (other.firstElementChild as HTMLElement).focus();
        expect(layerHoldingFocusOutside(root)).toBe(other);
        (palette.firstElementChild as HTMLElement).focus();
        expect(layerHoldingFocusOutside(root)).toBe(palette);
        (page.firstElementChild as HTMLElement).focus();
        expect(layerHoldingFocusOutside(root)).toBeNull();
    });

    it('leaves focus alone when it goes to something outside the app, such as a password manager\'s menu on the body', () => {
        const root = build('<button id="a">A</button><button id="b">B</button>');
        const guard = (e: FocusEvent) => keepFocusInside(root, e);
        document.addEventListener('focusin', guard);
        const extension = document.createElement('div');
        extension.innerHTML = '<button id="fill">Fill</button>';
        document.body.appendChild(extension);
        const portal = document.createElement('div');
        portal.setAttribute('data-vora-portal', '');
        portal.innerHTML = '<button id="portalled">Portalled</button>';
        document.body.appendChild(portal);
        const page = build('<button id="page">Page</button>');

        document.getElementById('fill')?.focus();
        expect(document.getElementById('fill')).toHaveFocus();
        document.getElementById('portalled')?.focus();
        expect(document.getElementById('a')).toHaveFocus();
        page.querySelector<HTMLElement>('#page')?.focus();
        expect(document.getElementById('a')).toHaveFocus();
        document.removeEventListener('focusin', guard);
    });

    it('forgets a Shift+Tab the browser kept inside a date field once that key is done, so a later stray focus enters at the first control', async () => {
        const root = build('<button id="a">A</button><input id="date" type="date" /><button id="c">C</button>');
        const outside = build('<button id="outside">Outside</button>');
        const guard = (e: FocusEvent) => keepFocusInside(root, e);
        document.addEventListener('focusin', guard);

        document.getElementById('date')?.focus();
        const back = tab(true);
        keepTabInside(root, back);
        expect(back.defaultPrevented).toBe(false);
        await new Promise(resolve => setTimeout(resolve));

        outside.querySelector<HTMLElement>('#outside')?.focus();
        expect(document.getElementById('a')).toHaveFocus();
        document.removeEventListener('focusin', guard);
    });

    it('enters a radio group with nothing checked at its last shown radio on Shift+Tab, skipping a hidden one', () => {
        const root = build(`
            <button id="first">First</button>
            <input type="radio" name="size" id="small" />
            <input type="radio" name="size" id="large" />
            <input type="radio" name="size" id="huge" hidden />
        `);

        document.getElementById('first')?.focus();
        keepTabInside(root, tab(true));
        expect(document.getElementById('large')).toHaveFocus();
    });

    it('enters a frame at its end on Shift+Tab from outside the modal, as on the wrap from its first control', () => {
        const root = build('<button id="close">Close</button><iframe id="frame" title="Video"></iframe><span tabindex="0" data-focus-sentinel="" id="after"></span>');
        const outside = build('<button id="outside">Outside</button>');

        outside.querySelector<HTMLElement>('#outside')?.focus();
        const back = tab(true);
        keepTabInside(root, back);

        expect(back.defaultPrevented).toBe(false);
        expect(document.getElementById('after')).toHaveFocus();
    });
});
