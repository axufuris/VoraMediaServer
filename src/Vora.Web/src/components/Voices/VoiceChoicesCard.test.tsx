import { beforeEach, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import VoiceChoicesCard from './VoiceChoicesCard';
import { voiceService } from '../../api/Voices/voiceService';
import { DialogProvider } from '../../dialogs';

vi.mock('../../api/Voices/voiceService', () => ({ voiceService: { list: vi.fn(), getChoices: vi.fn(), saveChoices: vi.fn(), speak: vi.fn() } }));

const list = {
    areReady: true, defaultVoice: 'heart', inUse: {},
    voices: [{ id: 'heart', name: 'Heart', language: 'en-US' }, { id: 'george', name: 'George', language: 'en-GB' }],
};
const otherwise = { ebook: 'heart', comic: 'heart', comicNarrator: 'george' };
const show = () => render(<DialogProvider><VoiceChoicesCard owner="mine" serverId="server" description="" /></DialogProvider>);

beforeEach(() => {
    vi.clearAllMocks();
    vi.mocked(voiceService.list).mockResolvedValue(list);
    vi.mocked(voiceService.getChoices).mockResolvedValue({ chosen: { ebook: 'heart', comic: 'george' }, otherwise });
    vi.mocked(voiceService.saveChoices).mockImplementation((_, chosen) => Promise.resolve({ chosen, otherwise }));
});

it('shows what was picked and what counts otherwise, and saves a pick without touching the others', async () => {
    show();
    expect(await screen.findByLabelText('Speech in comics')).toHaveValue('george');
    expect(screen.getByLabelText('Captions in comics')).toHaveDisplayValue('Server default (George)');
    expect(screen.getByLabelText('Ebooks')).toHaveValue('heart');

    fireEvent.change(screen.getByLabelText('Speech in comics'), { target: { value: '' } });

    await waitFor(() => expect(screen.getByLabelText('Speech in comics')).toHaveDisplayValue('Server default (Heart)'));
    expect(voiceService.saveChoices).toHaveBeenCalledWith('mine', { ebook: 'heart', comic: null }, 'server');
});

it('stays away while the server has no voices, or is too old to keep a choice', async () => {
    vi.mocked(voiceService.list).mockResolvedValueOnce({ ...list, areReady: false }).mockResolvedValueOnce({ ...list, inUse: undefined });
    show();
    show();

    await waitFor(() => expect(voiceService.list).toHaveBeenCalledTimes(2));
    expect(screen.queryByLabelText('Speech in comics')).not.toBeInTheDocument();
    expect(voiceService.getChoices).not.toHaveBeenCalled();
});

it('keeps a speed for the profile, and leaves it out where the server is too old or for the whole server', async () => {
    vi.mocked(voiceService.getChoices).mockResolvedValue({ chosen: { ebook: 'heart' }, otherwise: { ...otherwise, speed: 1 } });
    const { unmount } = show();
    fireEvent.change(await screen.findByLabelText('Speed'), { target: { value: '1.5' } });
    await waitFor(() => expect(voiceService.saveChoices).toHaveBeenCalledWith('mine', { ebook: 'heart', speed: 1.5 }, 'server'));
    unmount();

    const everyone = render(<DialogProvider><VoiceChoicesCard owner="defaults" description="" /></DialogProvider>);
    await screen.findByLabelText('Ebooks');
    expect(screen.queryByLabelText('Speed')).not.toBeInTheDocument();
    everyone.unmount();

    vi.mocked(voiceService.getChoices).mockResolvedValue({ chosen: {}, otherwise });
    show();
    await screen.findByLabelText('Ebooks');
    expect(screen.queryByLabelText('Speed')).not.toBeInTheDocument();
});

it('plays the voice that is picked, or the one that counts otherwise, and stops it again', async () => {
    const play = vi.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue();
    const pause = vi.spyOn(HTMLMediaElement.prototype, 'pause').mockImplementation(() => undefined);
    vi.mocked(voiceService.getChoices).mockResolvedValue({ chosen: { comic: 'george', speed: 1.25 }, otherwise: { ...otherwise, speed: 1 } });
    vi.mocked(voiceService.speak).mockResolvedValue({ url: '/clip', seconds: 3, words: [], expiresAt: '' });
    show();

    fireEvent.click((await screen.findAllByRole('button', { name: 'Listen to George' }))[0]);
    await waitFor(() => expect(play).toHaveBeenCalledTimes(1));
    expect(voiceService.speak).toHaveBeenCalledWith("Hello, I'm George. This is how I sound when I read to you.", 'george', 'server');
    expect((play.mock.contexts[0] as HTMLAudioElement).playbackRate).toBe(1.25);

    pause.mockClear();
    fireEvent.click(screen.getByRole('button', { name: 'Stop' }));
    expect(pause).toHaveBeenCalled();
    expect(screen.queryByRole('button', { name: 'Stop' })).not.toBeInTheDocument();

    fireEvent.click(screen.getByRole('button', { name: 'Listen to Heart' }));
    await waitFor(() => expect(voiceService.speak).toHaveBeenLastCalledWith(expect.stringContaining('Heart'), 'heart', 'server'));
    play.mockRestore();
    pause.mockRestore();
});
