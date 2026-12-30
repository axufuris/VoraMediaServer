/** In the admin's own time zone. `end` is the first moment after the holiday. */
export interface HolidayDates { start: Date; end: Date }

function easterSunday(year: number): Date {
    // The Gregorian calculation published by Meeus, Jones and Butcher.
    const a = year % 19;
    const b = Math.floor(year / 100);
    const c = year % 100;
    const h = (19 * a + b - Math.floor(b / 4) - Math.floor((b - Math.floor((b + 8) / 25) + 1) / 3) + 15) % 30;
    const l = (32 + 2 * (b % 4) + 2 * Math.floor(c / 4) - h - (c % 4)) % 7;
    const m = Math.floor((a + 11 * h + 22 * l) / 451);
    const n = h + l - 7 * m + 114;
    return new Date(year, Math.floor(n / 31) - 1, (n % 31) + 1);
}

function fourthThursdayOfNovember(year: number): Date {
    const first = new Date(year, 10, 1).getDay();
    return new Date(year, 10, 1 + ((4 - first + 7) % 7) + 21);
}

const around = (day: Date, before: number, after: number): HolidayDates => ({
    start: new Date(day.getFullYear(), day.getMonth(), day.getDate() - before),
    end: new Date(day.getFullYear(), day.getMonth(), day.getDate() + after),
});

const DATES: Record<string, (year: number) => HolidayDates> = {
    'new-year': year => around(new Date(year + 1, 0, 1), 2, 2),
    'valentines-day': year => around(new Date(year, 1, 14), 4, 1),
    'st-patricks-day': year => around(new Date(year, 2, 17), 3, 1),
    'easter': year => around(easterSunday(year), 3, 2),
    'independence-day': year => around(new Date(year, 6, 4), 3, 2),
    'halloween': year => around(new Date(year, 9, 31), 14, 1),
    'thanksgiving': year => around(fourthThursdayOfNovember(year), 3, 4),
    'christmas': year => around(new Date(year, 11, 25), 24, 3),
};

/** The holiday going on now, or else the next one. */
export function nextHolidayDates(id: string, now: Date): HolidayDates | null {
    const dates = DATES[id];
    if (!dates) return null;
    const year = now.getFullYear();
    return [year - 1, year, year + 1].map(dates).find(({ end }) => end > now) ?? null;
}

export function formatDays({ start, end }: HolidayDates): string {
    const lastDay = new Date(end.getFullYear(), end.getMonth(), end.getDate() - 1);
    const day: Intl.DateTimeFormatOptions = { month: 'short', day: 'numeric' };
    return `${start.toLocaleDateString(undefined, day)} to ${lastDay.toLocaleDateString(undefined, { ...day, year: 'numeric' })}`;
}
