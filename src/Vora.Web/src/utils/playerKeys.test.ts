import { beforeEach, describe, expect, it } from 'vitest';
import { DEFAULT_PLAYER_KEY_STEPS, currentPlayerKeySteps, isTypingTarget, nextVolume, playerKeyAction, readPlayerKeySteps, skipStepsOf, spaceBelongsToTarget } from './playerKeys';
import { serverVault } from './serverVault';
import { StorageKeys } from './storageKeys';

const key = (name: string, modifiers: Partial<{ altKey: boolean; ctrlKey: boolean; metaKey: boolean; shiftKey: boolean }> = {}) =>
    ({ key: name, altKey: false, ctrlKey: false, metaKey: false, shiftKey: false, ...modifiers });

describe('playerKeyAction', () => {
    const steps = { backSeconds: 10, forwardSeconds: 30, volumePercent: 5 };

    it.each([
        ['ArrowRight', { kind: 'seek', seconds: 30 }],
        ['ArrowLeft', { kind: 'seek', seconds: -10 }],
        ['ArrowUp', { kind: 'volume', percent: 5 }],
        ['ArrowDown', { kind: 'volume', percent: -5 }],
    ])('maps %s', (name, action) => {
        expect(playerKeyAction(key(name), steps, true)).toEqual(action);
    });

    it('uses the saved steps', () => {
        const saved = { backSeconds: 5, forwardSeconds: 15, volumePercent: 10 };
        expect(playerKeyAction(key('ArrowRight'), saved, true)).toEqual({ kind: 'seek', seconds: 15 });
        expect(playerKeyAction(key('ArrowLeft'), saved, true)).toEqual({ kind: 'seek', seconds: -5 });
        expect(playerKeyAction(key('ArrowDown'), saved, true)).toEqual({ kind: 'volume', percent: -10 });
    });

    it('leaves Left and Right alone where the stream cannot seek, but still changes the volume', () => {
        expect(playerKeyAction(key('ArrowLeft'), steps, false)).toBeNull();
        expect(playerKeyAction(key('ArrowRight'), steps, false)).toBeNull();
        expect(playerKeyAction(key('ArrowUp'), steps, false)).toEqual({ kind: 'volume', percent: 5 });
    });

    it('leaves a key held with Alt, Ctrl or Meta to the browser', () => {
        expect(playerKeyAction(key('ArrowLeft', { altKey: true }), steps, true)).toBeNull();
        expect(playerKeyAction(key('ArrowRight', { ctrlKey: true }), steps, true)).toBeNull();
        expect(playerKeyAction(key('ArrowUp', { metaKey: true }), steps, true)).toBeNull();
        expect(playerKeyAction(key(' ', { ctrlKey: true }), steps, true)).toBeNull();
    });

    it('answers Shift with an arrow the same as the plain arrow', () => {
        expect(playerKeyAction(key('ArrowRight', { shiftKey: true }), steps, true)).toEqual({ kind: 'seek', seconds: 30 });
        expect(playerKeyAction(key('ArrowDown', { shiftKey: true }), steps, true)).toEqual({ kind: 'volume', percent: -5 });
    });

    it('answers only Shift with an arrow where the plain arrows move focus', () => {
        expect(playerKeyAction(key('ArrowRight'), steps, true, false)).toBeNull();
        expect(playerKeyAction(key('ArrowUp'), steps, true, false)).toBeNull();
        expect(playerKeyAction(key('ArrowLeft', { shiftKey: true }), steps, true, false)).toEqual({ kind: 'seek', seconds: -10 });
        expect(playerKeyAction(key('ArrowUp', { shiftKey: true }), steps, true, false)).toEqual({ kind: 'volume', percent: 5 });
    });

    it('plays and pauses on Space, and leaves Shift+Space to scroll the page', () => {
        expect(playerKeyAction(key(' '), steps, true)).toEqual({ kind: 'playPause' });
        expect(playerKeyAction(key(' '), steps, false, false)).toEqual({ kind: 'playPause' });
        expect(playerKeyAction(key('Spacebar'), steps, true)).toEqual({ kind: 'playPause' });
        expect(playerKeyAction(key(' ', { shiftKey: true }), steps, true)).toBeNull();
    });

    it('ignores every other key', () => {
        expect(playerKeyAction(key('k'), steps, true)).toBeNull();
        expect(playerKeyAction(key('Enter'), steps, true)).toBeNull();
    });
});

describe('spaceBelongsToTarget', () => {
    const element = <K extends keyof HTMLElementTagNameMap>(tag: K, setup?: (el: HTMLElementTagNameMap[K]) => void) => {
        const el = document.createElement(tag);
        setup?.(el);
        return el;
    };

    it('leaves Space to a focused button, link, box or field, down to the icon inside a button', () => {
        const button = element('button');
        const icon = element('span');
        button.appendChild(icon);
        document.body.appendChild(button);

        expect(spaceBelongsToTarget(button)).toBe(true);
        expect(spaceBelongsToTarget(icon)).toBe(true);
        expect(spaceBelongsToTarget(element('a', el => { el.href = '/library/1'; }))).toBe(true);
        expect(spaceBelongsToTarget(element('input', el => { el.type = 'checkbox'; }))).toBe(true);
        expect(spaceBelongsToTarget(element('input'))).toBe(true);
        expect(spaceBelongsToTarget(element('div', el => el.setAttribute('role', 'menuitem')))).toBe(true);
        button.remove();
    });

    it('gives Space to the player on a slider, the picture or the page', () => {
        expect(spaceBelongsToTarget(element('input', el => { el.type = 'range'; }))).toBe(false);
        expect(spaceBelongsToTarget(element('div', el => el.setAttribute('role', 'slider')))).toBe(false);
        expect(spaceBelongsToTarget(element('video'))).toBe(false);
        expect(spaceBelongsToTarget(document.body)).toBe(false);
        expect(spaceBelongsToTarget(null)).toBe(false);
    });

    it('gives Space to the player on a skip prompt, down to the icon inside it', () => {
        const skip = element('button', el => el.setAttribute('data-player-space', ''));
        const icon = element('span');
        skip.appendChild(icon);

        expect(spaceBelongsToTarget(skip)).toBe(false);
        expect(spaceBelongsToTarget(icon)).toBe(false);
    });
});

describe('isTypingTarget', () => {
    const element = <K extends keyof HTMLElementTagNameMap>(tag: K, setup?: (el: HTMLElementTagNameMap[K]) => void) => {
        const el = document.createElement(tag);
        setup?.(el);
        return el;
    };

    it('treats text fields, text areas and lists as typing', () => {
        expect(isTypingTarget(element('input'))).toBe(true);
        expect(isTypingTarget(element('input', el => { el.type = 'search'; }))).toBe(true);
        expect(isTypingTarget(element('input', el => { el.type = 'number'; }))).toBe(true);
        expect(isTypingTarget(element('textarea'))).toBe(true);
        expect(isTypingTarget(element('select'))).toBe(true);
    });

    it('treats an editable region as typing, down to the element inside it', () => {
        const editor = element('div', el => el.setAttribute('contenteditable', 'true'));
        const inner = element('span');
        editor.appendChild(inner);
        document.body.appendChild(editor);

        expect(isTypingTarget(editor)).toBe(true);
        expect(isTypingTarget(inner)).toBe(true);
        editor.remove();
    });

    it('does not treat the volume slider, buttons or the page as typing', () => {
        expect(isTypingTarget(element('input', el => { el.type = 'range'; }))).toBe(false);
        expect(isTypingTarget(element('input', el => { el.type = 'checkbox'; }))).toBe(false);
        expect(isTypingTarget(element('button'))).toBe(false);
        expect(isTypingTarget(element('div'))).toBe(false);
        expect(isTypingTarget(element('div', el => el.setAttribute('contenteditable', 'false')))).toBe(false);
        expect(isTypingTarget(window)).toBe(false);
        expect(isTypingTarget(null)).toBe(false);
    });
});

describe('nextVolume', () => {
    it('steps in whole percents without drifting', () => {
        expect(nextVolume(0.15, 5)).toBe(0.2);
        expect(nextVolume(0.7, -5)).toBe(0.65);
    });

    it('stops at silent and at full', () => {
        expect(nextVolume(0.98, 5)).toBe(1);
        expect(nextVolume(1, 5)).toBe(1);
        expect(nextVolume(0.03, -5)).toBe(0);
        expect(nextVolume(0, -5)).toBe(0);
    });
});

describe('readPlayerKeySteps', () => {
    beforeEach(() => localStorage.clear());

    it('defaults to back 10 seconds, forward 30 and 5% with nothing saved', () => {
        expect(readPlayerKeySteps('profile', 'device')).toEqual({ backSeconds: 10, forwardSeconds: 30, volumePercent: 5 });
        expect(DEFAULT_PLAYER_KEY_STEPS).toEqual({ backSeconds: 10, forwardSeconds: 30, volumePercent: 5 });
    });

    it('reads the steps saved with the playback settings for this profile and device', () => {
        localStorage.setItem('playback_prefs_profile_device', JSON.stringify({ bitrate: 20, skipBackSeconds: 30, skipForwardSeconds: 5, volumeStepPercent: 10 }));

        expect(readPlayerKeySteps('profile', 'device')).toEqual({ backSeconds: 30, forwardSeconds: 5, volumePercent: 10 });
        expect(readPlayerKeySteps('someone-else', 'device')).toEqual({ backSeconds: 10, forwardSeconds: 30, volumePercent: 5 });
    });

    it('falls back for a value the settings never offer', () => {
        localStorage.setItem('playback_prefs_profile_device', JSON.stringify({ skipBackSeconds: 7, skipForwardSeconds: '15', volumeStepPercent: '5' }));

        expect(readPlayerKeySteps('profile', 'device')).toEqual({ backSeconds: 10, forwardSeconds: 30, volumePercent: 5 });
    });

    it('reads one step an older version saved as both skips, unless it was the old default of 10', () => {
        localStorage.setItem('playback_prefs_profile_device', JSON.stringify({ seekStepSeconds: 15, volumeStepPercent: 2 }));
        expect(readPlayerKeySteps('profile', 'device')).toEqual({ backSeconds: 15, forwardSeconds: 15, volumePercent: 2 });

        localStorage.setItem('playback_prefs_profile_device', JSON.stringify({ seekStepSeconds: 10 }));
        expect(readPlayerKeySteps('profile', 'device')).toEqual({ backSeconds: 10, forwardSeconds: 30, volumePercent: 5 });

        localStorage.setItem('playback_prefs_profile_device', JSON.stringify({ seekStepSeconds: 7 }));
        expect(readPlayerKeySteps('profile', 'device')).toEqual({ backSeconds: 10, forwardSeconds: 30, volumePercent: 5 });
    });

    it('lets skip back and forward win over the older one step, each on its own', () => {
        expect(skipStepsOf({ seekStepSeconds: 15, skipBackSeconds: 5, skipForwardSeconds: 30 })).toEqual({ backSeconds: 5, forwardSeconds: 30 });
        expect(skipStepsOf({ seekStepSeconds: 15, skipBackSeconds: 5 })).toEqual({ backSeconds: 5, forwardSeconds: 15 });
        expect(skipStepsOf({ skipForwardSeconds: 10 })).toEqual({ backSeconds: 10, forwardSeconds: 10 });
        expect(skipStepsOf(null)).toEqual({ backSeconds: 10, forwardSeconds: 30 });
    });

    it('treats the bare number older settings hold, or unreadable JSON, as nothing saved', () => {
        localStorage.setItem('playback_prefs_profile_device', '0');
        expect(readPlayerKeySteps('profile', 'device')).toEqual({ backSeconds: 10, forwardSeconds: 30, volumePercent: 5 });

        localStorage.setItem('playback_prefs_profile_device', '{not json');
        expect(readPlayerKeySteps('profile', 'device')).toEqual({ backSeconds: 10, forwardSeconds: 30, volumePercent: 5 });
    });
});

describe('currentPlayerKeySteps on more than one server', () => {
    const tokenFor = (profileId: string) => `header.${btoa(JSON.stringify({ sub: profileId }))}.signature`;

    beforeEach(() => {
        localStorage.clear();
        localStorage.setItem(StorageKeys.deviceId, 'device-1');
        localStorage.setItem(StorageKeys.profileToken, tokenFor('profile-1'));
        serverVault.addOrUpdateServer({ id: 'second', name: 'Second', url: 'http://second', token: tokenFor('profile-2'), profileId: 'profile-2', isAdmin: false });
        localStorage.setItem(StorageKeys.playbackPrefs('profile-1', 'device-1'), JSON.stringify({ skipBackSeconds: 15, skipForwardSeconds: 15, volumeStepPercent: 2 }));
        localStorage.setItem(StorageKeys.playbackPrefs('profile-2', 'device-1'), JSON.stringify({ skipBackSeconds: 30, skipForwardSeconds: 5, volumeStepPercent: 10 }));
    });

    it('reads the steps saved for the profile of the server the media plays from', () => {
        expect(currentPlayerKeySteps('second')).toEqual({ backSeconds: 30, forwardSeconds: 5, volumePercent: 10 });
        expect(currentPlayerKeySteps()).toEqual({ backSeconds: 15, forwardSeconds: 15, volumePercent: 2 });
    });
});
