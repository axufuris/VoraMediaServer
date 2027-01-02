import { act, fireEvent, render, screen } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import ComicReader from './ComicReader';
import { SETTINGS_KEY } from './comicReaderSettings';
import { madeUpPages } from './madeUpPages';
import type { ComicTextRegion } from './spokenText';

class MadeUpUtterance {
    onend: (() => void) | null = null;
    onerror: ((event: { error: string }) => void) | null = null;
    rate = 1;
    pitch = 1;
    lang = '';
    voice = null;
    text: string;
    constructor(text: string) { this.text = text; }
}

let spoken: MadeUpUtterance[] = [];
const cancel = vi.fn();
const findText = vi.fn();
const findPanels = vi.fn();
const onPageFailed = vi.fn();

const say = (text: string, more: Partial<ComicTextRegion> = {}): ComicTextRegion => ({ kind: 'Speech', text, left: 0.1, top: 0.1, width: 0.2, height: 0.1, panel: 0, ...more });
const press = (key: string) => fireEvent.keyDown(document.activeElement ?? document.body, { key });
const where = () => screen.getByRole('status').textContent;
const pages = () => madeUpPages(3).map(page => ({ ...page, textAddress: `/made-up/${page.index}/text`, panelsAddress: `/made-up/${page.index}/panels` }));
const pass = (ms: number) => act(() => vi.advanceTimersByTimeAsync(ms));
const finishSpeaking = async () => {
    act(() => spoken[spoken.length - 1].onend?.());
    await pass(700);
};

async function open(props: Partial<Parameters<typeof ComicReader>[0]> = {}) {
    render(<ComicReader title="Harbor Lights 1" pages={pages()} onProgress={vi.fn()} onClose={vi.fn()} onPageFailed={onPageFailed} findText={findText} {...props} />);
    press('r');
    await pass(10);
}

beforeEach(() => {
    vi.useFakeTimers();
    spoken = [];
    vi.stubGlobal('SpeechSynthesisUtterance', MadeUpUtterance);
    vi.stubGlobal('speechSynthesis', { getVoices: () => [], speak: (utterance: MadeUpUtterance) => spoken.push(utterance), cancel });
    localStorage.clear();
    localStorage.setItem(SETTINGS_KEY, JSON.stringify({ tipsSeen: true }));
    findText.mockImplementation((address: string) => Promise.resolve(address.includes('/0/') ? [say('HELLO.'), say('BOOM', { kind: 'Sound' }), say('LATER', { kind: 'Caption', panel: 1 })] : []));
    findPanels.mockResolvedValue([{ left: 0, top: 0, width: 0.5, height: 1 }, { left: 0.5, top: 0, width: 0.5, height: 1 }]);
});

afterEach(() => {
    vi.useRealTimers();
    vi.unstubAllGlobals();
    vi.restoreAllMocks();
    vi.clearAllMocks();
});

it('says which voice reads while it reads aloud', async () => {
    const onAloudChange = vi.fn();
    await open({ onAloudChange });
    press('r');
    await pass(10);
    expect(onAloudChange.mock.calls.map(([voice]) => voice)).toEqual([null, "the device's voice", null]);
});

it('reads the texts in order without sound effects, then turns the page', async () => {
    await open();
    expect(spoken.map(each => each.text)).toEqual(['Hello.']);
    await finishSpeaking();
    expect(spoken.map(each => each.text)).toEqual(['Hello.', 'Later']);
    expect(spoken[1].pitch).toBeLessThan(1);
    expect(where()).toBe('Page 1 of 3');
    await finishSpeaking();
    expect(where()).toBe('Page 2 of 3');
});

it('lingers on pages without text and stops at the end', async () => {
    await open({ startPage: 1 });
    await pass(2600);
    expect(where()).toBe('Page 3 of 3');
    await pass(2600);
    expect(where()).toBe('The end');
    await pass(60_000);
    expect(spoken).toHaveLength(0);
});

it('goes panel by panel in Guided View', async () => {
    await open({ findPanels, startsGuided: true });
    expect(where()).toBe('Page 1 of 3');
    await pass(1300);
    expect(where()).toBe('Page 1 of 3 · Panel 1 of 2');
    expect(spoken.map(each => each.text)).toEqual(['Hello.']);
    await finishSpeaking();
    expect(where()).toBe('Page 1 of 3 · Panel 2 of 2');
    expect(spoken.map(each => each.text)).toEqual(['Hello.', 'Later']);
});

it('stops with R and goes on from the same text', async () => {
    await open();
    await finishSpeaking();
    press('r');
    expect(cancel).toHaveBeenCalled();
    press('r');
    await pass(10);
    expect(spoken.map(each => each.text)).toEqual(['Hello.', 'Later', 'Later']);
});

it('reads sound effects when asked to', async () => {
    localStorage.setItem(SETTINGS_KEY, JSON.stringify({ tipsSeen: true, readSounds: true, speed: 1.5 }));
    await open();
    await finishSpeaking();
    expect(spoken.map(each => each.text)).toEqual(['Hello.', 'Boom']);
    expect(spoken[0].rate).toBe(1.5);
});

it('follows the reader to another page', async () => {
    findText.mockImplementation((address: string) => Promise.resolve([say(`PAGE ${address.split('/')[2]}`)]));
    await open();
    press('ArrowRight');
    await pass(10);
    expect(spoken.map(each => each.text)).toEqual(['Page 0', 'Page 1']);
});

it('says so when a page cannot be read', async () => {
    vi.spyOn(console, 'warn').mockImplementation(() => undefined);
    findText.mockRejectedValue(new Error('gone'));
    await open();
    expect(onPageFailed).toHaveBeenCalledWith(0);
    await pass(61_000);
    expect(screen.getByRole('alert')).toHaveTextContent("This page can't be read aloud right now.");
    expect(where()).toBe('Page 1 of 3');
});

it('is not offered without a voice or without text', () => {
    render(<ComicReader title="Harbor Lights 1" pages={madeUpPages(2)} onProgress={vi.fn()} onClose={vi.fn()} findText={findText} />);
    expect(screen.queryByRole('button', { name: 'Read aloud' })).toBeNull();
    press('r');
    expect(findText).not.toHaveBeenCalled();
});

describe("Vora's voices", () => {
    class MadeUpAudio {
        src = '';
        playbackRate = 1;
        onended: (() => void) | null = null;
        onerror: (() => void) | null = null;
        pause = vi.fn();
        play = vi.fn().mockResolvedValue(undefined);
    }
    let audio: MadeUpAudio;
    const ask = vi.fn();
    const voraVoices = {
        list: { areReady: true, defaultVoice: 'heart', inUse: { comic: 'heart', comicNarrator: 'george' }, voices: [{ id: 'heart', name: 'Heart', language: 'en-US' }, { id: 'george', name: 'George', language: 'en-GB' }] }, ask,
    };
    const choose = (settings: object) => localStorage.setItem(SETTINGS_KEY, JSON.stringify({ tipsSeen: true, ...settings }));

    beforeEach(() => {
        vi.stubGlobal('Audio', class { constructor() { return audio = new MadeUpAudio(); } });
        ask.mockImplementation((text: string, voice: string) => Promise.resolve({ url: `/${voice}/${text}`, seconds: 1, words: [], expiresAt: '' }));
    });

    it('reads speech and captions with different voices and asks for the next text early', async () => {
        choose({ speed: 1.25 });
        await open({ voraVoices });

        expect(audio).toMatchObject({ src: '/heart/Hello.', playbackRate: 1.25 });
        expect(ask).toHaveBeenLastCalledWith('Later', 'george');
        expect(spoken).toHaveLength(0);

        act(() => audio.onended?.());
        await pass(300);
        expect(audio.src).toBe('/george/Later');
    });

    it('uses the voices of the profile', async () => {
        await open({ voraVoices: { ...voraVoices, list: { ...voraVoices.list, inUse: { comic: 'george', comicNarrator: 'gone' } } } });

        expect(audio.src).toBe('/george/Hello.');
        expect(ask).toHaveBeenLastCalledWith('Later', 'heart');
    });

    it('uses the voice that was picked, also when that is the device', async () => {
        choose({ dialogueVoice: 'vora:george', narratorVoice: 'device' });
        await open({ voraVoices });
        expect(audio.src).toBe('/george/Hello.');

        act(() => audio.onended?.());
        await pass(300);
        expect(spoken[0].text).toBe('Later');
    });

    it('goes on with the device when the server cannot speak', async () => {
        vi.spyOn(console, 'warn').mockImplementation(() => undefined);
        ask.mockRejectedValue(new Error('gone'));
        await open({ voraVoices });

        expect(spoken[0].text).toBe('Hello.');
    });

    it('leaves Japanese to the device', async () => {
        findText.mockResolvedValue([say('こんにちは')]);
        await open({ voraVoices });

        expect(ask).not.toHaveBeenCalled();
        expect(spoken[0].lang).toBe('ja');
    });

    it('works in a browser without a voice of its own, and stops when told', async () => {
        vi.stubGlobal('speechSynthesis', undefined);
        Reflect.deleteProperty(window, 'speechSynthesis');
        await open({ voraVoices });
        expect(audio.src).toBe('/heart/Hello.');

        press('r');
        await pass(1000);
        expect(audio.pause).toHaveBeenCalled();
        expect(audio.src).toBe('/heart/Hello.');
    });
});

it('tells an admin what is missing instead of hiding the button', async () => {
    const onAloudMissing = vi.fn();
    await open({ pages: madeUpPages(3), onAloudMissing });
    fireEvent.click(screen.getByRole('button', { name: 'Read aloud' }));
    expect(onAloudMissing).toHaveBeenCalledExactlyOnceWith({ text: true, voice: false });
    expect(spoken).toEqual([]);
});

it('has no button for anybody else when there is no text', async () => {
    await open({ pages: madeUpPages(3) });
    expect(screen.queryByRole('button', { name: 'Read aloud' })).not.toBeInTheDocument();
});
