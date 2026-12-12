import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import ListenBrainzConnectionPanel, { LISTENBRAINZ_SETTINGS_URL } from './ListenBrainzConnectionPanel';

const mocks = vi.hoisted(() => ({
    linkListenBrainz: vi.fn(),
    unlinkListenBrainz: vi.fn(),
    confirm: vi.fn(),
}));

vi.mock('../../api/Music/musicService', () => ({
    musicService: {
        linkListenBrainz: mocks.linkListenBrainz,
        unlinkListenBrainz: mocks.unlinkListenBrainz,
    },
}));
vi.mock('../../dialogs', () => ({
    useDialog: () => ({ alert: vi.fn(), confirm: (options: unknown) => mocks.confirm(options), prompt: vi.fn() }),
}));

describe('ListenBrainzConnectionPanel', () => {
    beforeEach(() => {
        mocks.linkListenBrainz.mockReset();
        mocks.unlinkListenBrainz.mockReset();
        mocks.confirm.mockReset();
    });

    afterEach(cleanup);

    it('links a pasted token and points to where the token lives', async () => {
        mocks.linkListenBrainz.mockResolvedValue({ username: 'andy' });
        const onChanged = vi.fn();
        render(<ListenBrainzConnectionPanel serverId="home" onChanged={onChanged} />);

        expect(screen.getByRole('link', { name: 'ListenBrainz settings page' })).toHaveAttribute('href', LISTENBRAINZ_SETTINGS_URL);
        fireEvent.change(screen.getByLabelText('User token'), { target: { value: '  my-token  ' } });
        fireEvent.click(screen.getByRole('button', { name: 'Link' }));

        await waitFor(() => expect(onChanged).toHaveBeenCalled());
        expect(mocks.linkListenBrainz).toHaveBeenCalledWith('my-token', 'home');
    });

    it('shows why ListenBrainz refused the token', async () => {
        mocks.linkListenBrainz.mockRejectedValue({ response: { data: { error: 'ListenBrainz did not accept that token.' } } });
        const onChanged = vi.fn();
        render(<ListenBrainzConnectionPanel onChanged={onChanged} />);

        fireEvent.change(screen.getByLabelText('User token'), { target: { value: 'bad' } });
        fireEvent.click(screen.getByRole('button', { name: 'Link' }));

        expect(await screen.findByText('ListenBrainz did not accept that token.')).toBeInTheDocument();
        expect(onChanged).not.toHaveBeenCalled();
    });

    it('asks for a token before calling the server', () => {
        render(<ListenBrainzConnectionPanel onChanged={vi.fn()} />);

        fireEvent.click(screen.getByRole('button', { name: 'Link' }));

        expect(screen.getByText('Paste your ListenBrainz user token first.')).toBeInTheDocument();
        expect(mocks.linkListenBrainz).not.toHaveBeenCalled();
    });

    it('shows the linked user, never a token field, and unlinks after confirming', async () => {
        mocks.confirm.mockResolvedValue(true);
        mocks.unlinkListenBrainz.mockResolvedValue(undefined);
        const onChanged = vi.fn();
        render(<ListenBrainzConnectionPanel linkedAs="andy" onChanged={onChanged} />);

        expect(screen.getByText('andy')).toBeInTheDocument();
        expect(screen.queryByLabelText('User token')).toBeNull();
        fireEvent.click(screen.getByRole('button', { name: 'Unlink' }));

        await waitFor(() => expect(onChanged).toHaveBeenCalled());
        expect(mocks.unlinkListenBrainz).toHaveBeenCalled();
    });
});
