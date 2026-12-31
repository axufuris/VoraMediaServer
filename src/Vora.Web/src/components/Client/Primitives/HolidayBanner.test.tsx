import { render, screen } from '@testing-library/react';
import { describe, expect, it } from 'vitest';
import { HOLIDAY_PICTURES } from '../../../theme/holidayPictures';
import { TemplateStyleContext } from '../../../theme/templateStyleContext';
import type { LogoPicture, TemplateStyle } from '../../../theme/types';
import HolidayBanner from './HolidayBanner';
import VoraLogo from './VoraLogo';

const show = (style: TemplateStyle) => render(
    <TemplateStyleContext value={style}><VoraLogo size={64} /><HolidayBanner /></TemplateStyleContext>,
);

const pictures = (container: HTMLElement) => [...container.querySelectorAll('img')].map(img => img.getAttribute('src'));

describe('holiday extras', () => {
    it('shows the greeting in its own colors, with the picture the logo wears', () => {
        const { container } = show({ banner: { message: 'Merry Christmas', fill: '#112233' }, logo: { picture: 'santa-hat' } });

        expect(screen.getByText('Merry Christmas').closest('p')).toHaveStyle({ background: '#112233' });
        expect(pictures(container)).toEqual([HOLIDAY_PICTURES['santa-hat'].url, HOLIDAY_PICTURES['santa-hat'].url]);
    });

    it('shows nothing extra without a message or a picture', () => {
        const { container } = show({ banner: { message: '  ' } });

        expect(container.querySelector('p')).toBeNull();
        expect(pictures(container)).toEqual([]);
    });

    it('leaves out a picture this version does not know', () => {
        expect(pictures(show({ logo: { picture: 'comet' as LogoPicture } }).container)).toEqual([]);
    });

    it('has a drawing for every picture', () => {
        expect(Object.values(HOLIDAY_PICTURES).every(({ url }) => Boolean(url))).toBe(true);
    });
});
