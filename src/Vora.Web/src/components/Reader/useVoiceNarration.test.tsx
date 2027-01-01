import { act, renderHook, waitFor } from '@testing-library/react';
import type { Utterance } from '../Voices/deviceVoice';
import type { VoraVoices } from '../Voices/useVoraVoices';
import { spokenLanguage, useVoiceNarration } from './useVoiceNarration';

const state = vi.hoisted(() => ({
    player: { isPlaying: false, togglePlayPause: vi.fn() },
    speaker: { speak: vi.fn(), prepare: vi.fn(), stop: vi.fn() },
    said: [] as { utterance: Utterance; finish: () => void; fail: () => void }[],
}));
vi.mock('../../contexts/usePlayer', () => ({ usePlayer: () => state.player }));
vi.mock('../Voices/useSpeaker', () => ({ VORA_VOICE: 'vora:', useSpeaker: () => state.speaker }));

const pages = [
    { href: 'one', items: [{ text: 'One.' }, { text: 'Two.' }] },
    { href: 'two', items: [{ text: 'Three.' }] },
];
const voices = { list: { areReady: true, voices: [], defaultVoice: 'emma', inUse: { ebook: 'george', comic: 'emma', comicNarrator: 'emma' } }, ask: vi.fn() } as unknown as VoraVoices;
const last = () => state.said[state.said.length - 1];

const open = (onFailed = vi.fn(), address: string | null = '/read/one/') => ({
    onFailed,
    ...renderHook(({ speed, at }) => useVoiceNarration({ address: at, settings: { voice: '', speed }, voraVoices: voices, onFailed }), { initialProps: { speed: 1, at: address } }),
});

describe('useVoiceNarration', () => {
    const load = vi.fn();

    beforeEach(() => {
        vi.clearAllMocks();
        vi.stubGlobal('fetch', load);
        load.mockResolvedValue({ ok: true, json: async () => pages });
        state.said.length = 0;
        state.player.isPlaying = false;
        state.speaker.prepare.mockResolvedValue(undefined);
        state.speaker.speak.mockImplementation((utterance: Utterance) => new Promise<void>((finish, reject) => { state.said.push({ utterance, finish, fail: () => reject(new Error('no voice')) }); }));
        vi.spyOn(console, 'error').mockImplementation(() => undefined);
    });
    afterEach(() => vi.unstubAllGlobals());

    it('is nothing without an address', () => {
        expect(open(vi.fn(), null).result.current).toBeUndefined();
    });

    it('reads from the chosen sentence in the ebook voice, prepares the next ones and ends with the book', async () => {
        const { result, rerender } = open();
        expect(load).not.toHaveBeenCalled();

        act(() => result.current!.onToggle(1));
        await waitFor(() => expect(state.said).toHaveLength(1));
        expect(load).toHaveBeenCalledWith('/read/one/narration.json');
        expect(last().utterance).toMatchObject({ text: 'Two.', voice: 'vora:george', speed: 1 });
        await waitFor(() => expect(state.speaker.prepare.mock.calls.map(([each]) => (each as Utterance).text)).toEqual(['Two.', 'Three.']));
        expect(result.current).toMatchObject({ seconds: 1, playing: true, started: true });

        rerender({ speed: 1.5, at: '/read/one/' });
        await act(async () => last().finish());
        await waitFor(() => expect(state.said).toHaveLength(2), { timeout: 2000 });
        expect(last().utterance).toMatchObject({ text: 'Three.', speed: 1.5 });

        await act(async () => last().finish());
        expect(result.current).toMatchObject({ playing: false, started: false, finished: true });
    });

    it('asks for the next sentence only once the one before it is made', async () => {
        const made: (() => void)[] = [];
        state.speaker.prepare.mockImplementation(() => new Promise<void>(resolve => { made.push(resolve); }));
        const { result } = open();
        act(() => result.current!.onToggle(0));
        await waitFor(() => expect(made).toHaveLength(1));
        await act(async () => made[0]());
        expect(state.speaker.prepare.mock.calls.map(([each]) => (each as Utterance).text)).toEqual(['One.', 'Two.']);

        act(() => result.current!.onToggle());
        await act(async () => made[1]());
        expect(made).toHaveLength(2);
    });

    it('pauses, goes on from the same sentence, and jumps', async () => {
        const { result } = open();
        act(() => result.current!.onToggle(0));
        await waitFor(() => expect(state.said).toHaveLength(1));

        await act(async () => { result.current!.onToggle(); last().finish(); });
        expect(state.said).toHaveLength(1);
        expect(result.current).toMatchObject({ seconds: 0, playing: false, started: true });

        act(() => result.current!.onToggle());
        await waitFor(() => expect(state.said).toHaveLength(2));
        expect(last().utterance.text).toBe('One.');

        act(() => result.current!.onSeek(2));
        await waitFor(() => expect(last().utterance.text).toBe('Three.'));
        expect(load).toHaveBeenCalledTimes(1);
    });

    it('quiets other music when it starts, and stops when other music starts', async () => {
        state.player.isPlaying = true;
        const { result, rerender } = open();
        act(() => result.current!.onToggle(0));
        expect(state.player.togglePlayPause).toHaveBeenCalledTimes(1);

        state.player.isPlaying = false;
        rerender({ speed: 1, at: '/read/one/' });
        await waitFor(() => expect(result.current!.playing).toBe(true));
        state.player.isPlaying = true;
        rerender({ speed: 1, at: '/read/one/' });
        expect(result.current!.playing).toBe(false);
    });

    it('says so when it cannot go on, and loads the sentences again on the next press', async () => {
        const { result, onFailed } = open();
        act(() => result.current!.onToggle(0));
        await waitFor(() => expect(state.said).toHaveLength(1));

        await act(async () => last().fail());
        expect(onFailed).toHaveBeenCalledTimes(1);
        expect(result.current!.playing).toBe(false);

        act(() => result.current!.onToggle(0));
        await waitFor(() => expect(load).toHaveBeenCalledTimes(2));
    });
});

describe('spokenLanguage', () => {
    it('names only languages other than English', () => {
        expect(['en-GB', 'eng', '', null, 'de-AT', 'fr_CA'].map(spokenLanguage)).toEqual([undefined, undefined, undefined, undefined, 'de', 'fr']);
    });
});
