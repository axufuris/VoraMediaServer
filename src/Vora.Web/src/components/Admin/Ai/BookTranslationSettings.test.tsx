import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { expect, it, vi } from 'vitest';
import BookTranslationSettings from './BookTranslationSettings';

const mocks = vi.hoisted(() => ({ getServerSettings: vi.fn(), updateServerSettings: vi.fn() }));
vi.mock('../../../api/System/systemSettingsAdminService', () => ({ systemSettingsAdminService: mocks }));

it('says what is sent and where, and leaves recaps alone when it is turned on', async () => {
    mocks.getServerSettings.mockResolvedValue({ enableBookRecaps: false, enableBookTranslation: false });
    render(<BookTranslationSettings sentTo="ai.example.test" />);
    const toggle = screen.getByRole('switch', { name: 'Translate in books' });
    await waitFor(() => expect(toggle).toBeEnabled());

    expect(toggle).not.toBeChecked();
    expect(screen.getByText(/the selected words, up to 1,500 characters at a time, sent to ai\.example\.test/)).toBeInTheDocument();
    fireEvent.click(toggle);

    await waitFor(() => expect(toggle).toBeChecked());
    expect(mocks.updateServerSettings).toHaveBeenCalledWith({ enableBookRecaps: false, enableBookTranslation: true }, undefined);
});
