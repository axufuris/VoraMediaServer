import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { expect, it, vi } from 'vitest';
import BookRecapsSettings from './BookRecapsSettings';

const mocks = vi.hoisted(() => ({ getServerSettings: vi.fn(), updateServerSettings: vi.fn() }));
vi.mock('../../../api/System/systemSettingsAdminService', () => ({ systemSettingsAdminService: mocks }));

it('says what is sent and where, and keeps the other settings when it is turned on', async () => {
    mocks.getServerSettings.mockResolvedValue({ enableDailyMixes: true, enableBookRecaps: false });
    render(<BookRecapsSettings sentTo="ai.example.test" />);
    const toggle = screen.getByRole('switch', { name: 'Book recaps' });
    await waitFor(() => expect(toggle).toBeEnabled());

    expect(toggle).not.toBeChecked();
    expect(screen.getByText(/the text of the book up to that page, sent to ai\.example\.test/)).toBeInTheDocument();
    fireEvent.click(toggle);

    await waitFor(() => expect(toggle).toBeChecked());
    expect(mocks.updateServerSettings).toHaveBeenCalledWith({ enableDailyMixes: true, enableBookRecaps: true }, undefined);
});
