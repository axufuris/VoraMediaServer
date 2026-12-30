import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { clientTemplateService, type AdminTemplateVM, type HolidayTemplateVM, type TemplateScheduleVM } from '../../../api/System/clientTemplateService';
import HolidayDialog from './HolidayDialog';
import { nextHolidayDates } from './holidayDates';

const holiday = (id: string, name: string): HolidayTemplateVM => ({ id, name, description: '', thumbnail: 'data:,', added: false });

describe('HolidayDialog', () => {
    beforeEach(() => {
        vi.restoreAllMocks();
        vi.spyOn(clientTemplateService, 'getHolidays').mockResolvedValue([holiday('halloween', 'Halloween'), holiday('christmas', 'Christmas')]);
        vi.spyOn(clientTemplateService, 'addHoliday').mockResolvedValue({} as AdminTemplateVM);
    });

    it('adds the template and schedules it for the next time the holiday comes', async () => {
        const createSchedule = vi.spyOn(clientTemplateService, 'createSchedule').mockResolvedValue({} as TemplateScheduleVM);
        const onAdded = vi.fn();
        const onClose = vi.fn();
        render(<HolidayDialog schedules={[]} onClose={onClose} onAdded={onAdded} />);

        fireEvent.click(await screen.findByLabelText('Halloween'));
        fireEvent.click(screen.getByRole('button', { name: 'Add holiday' }));

        await waitFor(() => expect(onClose).toHaveBeenCalled());
        const dates = nextHolidayDates('halloween', new Date())!;
        expect(clientTemplateService.addHoliday).toHaveBeenCalledExactlyOnceWith('halloween', undefined);
        expect(createSchedule).toHaveBeenCalledExactlyOnceWith(expect.objectContaining({
            templateId: 'halloween', startsAtUtc: dates.start.toISOString(), endsAtUtc: dates.end.toISOString(), enabled: true,
        }), undefined);
        expect(onAdded).toHaveBeenCalled();
    });

    it('does not offer a holiday that is already scheduled', async () => {
        const dates = nextHolidayDates('christmas', new Date())!;
        const schedule = { templateId: 'christmas', startsAtUtc: dates.start.toISOString(), endsAtUtc: dates.end.toISOString() } as TemplateScheduleVM;
        render(<HolidayDialog schedules={[schedule]} onClose={vi.fn()} onAdded={vi.fn()} />);

        expect(await screen.findByText('Scheduled')).toBeTruthy();
        expect(screen.queryByLabelText('Christmas')).toBeNull();
    });

    it('stays open and says why when the server refuses', async () => {
        vi.spyOn(clientTemplateService, 'createSchedule').mockRejectedValue({ response: { data: { message: 'No room.' } } });
        const onClose = vi.fn();
        const onAdded = vi.fn();
        render(<HolidayDialog schedules={[]} onClose={onClose} onAdded={onAdded} />);

        fireEvent.click(await screen.findByLabelText('Halloween'));
        fireEvent.click(screen.getByRole('button', { name: 'Add holiday' }));

        expect((await screen.findByRole('alert')).textContent).toBe('No room.');
        expect(onClose).not.toHaveBeenCalled();
        expect(onAdded).toHaveBeenCalled();
    });
});
