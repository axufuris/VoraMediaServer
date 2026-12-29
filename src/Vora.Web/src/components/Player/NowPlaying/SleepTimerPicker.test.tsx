import { afterEach, describe, expect, it, vi } from 'vitest';
import { act, cleanup, render, screen, within } from '@testing-library/react';
import SleepTimerPicker from './SleepTimerPicker';
import { SleepTimerContext, type SleepTimerContextType } from '../../../contexts/useSleepTimer';

const idle: SleepTimerContextType = { sleepTimer: null, lastMinutes: 30, startSleepTimer: vi.fn(), cancelSleepTimer: vi.fn() };
const running: SleepTimerContextType = { ...idle, sleepTimer: { kind: 'duration', minutes: 30, endsAt: Date.now() + 30 * 60_000 } };

const picker = (sleep: SleepTimerContextType) => (
    <SleepTimerContext.Provider value={sleep}>
        <div data-vora-client="">
            <SleepTimerPicker />
            <p>Elsewhere on the page</p>
        </div>
    </SleepTimerContext.Provider>
);

afterEach(() => cleanup());

describe('SleepTimerPicker', () => {
    it('names each preset by the words it shows first, then in full', () => {
        render(picker(idle));
        const group = screen.getByRole('group', { name: 'Sleep timer' });

        expect(within(group).getAllByRole('button').map(button => button.textContent)).toEqual([
            '5m, 5 minutes', '15m, 15 minutes', '30m, 30 minutes, last used', '45m, 45 minutes', '60m, 60 minutes', '90m, 90 minutes', 'End of current track',
        ]);
        for (const minutes of [5, 15, 30, 45, 60, 90]) {
            const preset = within(group).getByRole('button', { name: new RegExp(`^${minutes}m, ${minutes} minutes`) });
            expect(preset.querySelector('[aria-hidden="true"]')).toBeNull();
        }
    });

    it('hands focus to the last preset when the timer ends while Cancel has it', () => {
        const { rerender } = render(picker(running));
        screen.getByRole('button', { name: 'Cancel the sleep timer' }).focus();

        rerender(picker(idle));

        expect(screen.getByRole('button', { name: '30m, 30 minutes, last used' })).toHaveFocus();
    });

    it('still hands focus on when Cancel loses it only by going away, as some browsers report', () => {
        const { rerender } = render(picker(running));
        const cancel = screen.getByRole('button', { name: 'Cancel the sleep timer' });
        cancel.focus();

        act(() => {
            cancel.blur();
            rerender(picker(idle));
        });

        expect(screen.getByRole('button', { name: '30m, 30 minutes, last used' })).toHaveFocus();
    });

    it('leaves focus alone when the timer ends after focus left the picker for nowhere in particular', async () => {
        const { rerender } = render(picker(running));
        const cancel = screen.getByRole('button', { name: 'Cancel the sleep timer' });
        cancel.focus();
        cancel.blur();
        await act(() => Promise.resolve());
        expect(document.activeElement).toBe(document.body);

        rerender(picker(idle));

        expect(document.activeElement).toBe(document.body);
    });
});
