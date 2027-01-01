import { beforeEach, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import VoiceChoicesCard from './VoiceChoicesCard';
import { voiceService } from '../../api/Voices/voiceService';
import { DialogProvider } from '../../dialogs';

vi.mock('../../api/Voices/voiceService', () => ({ voiceService: { list: vi.fn(), getChoices: vi.fn(), saveChoices: vi.fn() } }));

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
