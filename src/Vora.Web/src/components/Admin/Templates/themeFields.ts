import type { ThemeManifest } from '../../../theme/types';
import type { PictureSlotInfo } from './TemplatePictures';
import { FIELD_SECTIONS, type ColorField, type FieldGroup, type FieldSection } from './templateFields';

const sectionOf = (key: string): FieldSection => FIELD_SECTIONS.find(section => section.key === key)!;
const groupOf = (key: string, title: string): FieldGroup => sectionOf(key).groups.find(group => group.title === title)!;

const color = (path: string, label: string, automatic: ColorField['automatic'], info?: string): ColorField => ({ kind: 'color', path, label, automatic, info });

const isSolid = (manifest: ThemeManifest) => (manifest.style?.surfaces?.look ?? 'solid') === 'solid';
const solidOnly = (field: ColorField): ColorField => ({ ...field, shownWhen: isSolid });

/** Words that differ from the client templates' ones, by the setting's path. */
const ADMIN_WORDS: Record<string, { label?: string; info?: string; hint?: string }> = {
    'tokens.colors.bgSurface': { hint: 'Cards, the menu and dialogs.' },
    'tokens.colors.accent500': { hint: 'Main buttons, switches and what has focus.' },
    'tokens.colors.bgRaised': { info: 'Open menus and dialogs, and anything that sits on top of a card.' },
    'tokens.colors.bgSunken': { label: 'Sunken areas', info: 'The empty part of a progress bar, badges, and boxes set into a card.' },
    'tokens.colors.borderSubtle': { info: 'Lines between rows and around cards.' },
    'tokens.colors.borderStrong': { info: 'The edge of buttons and boxes you type in.' },
    'tokens.colors.textMuted': { info: 'Help text and small details such as dates and sizes.' },
    'tokens.radii.lg': { label: 'Cards' },
};

function forAdmin(group: FieldGroup): FieldGroup {
    return {
        ...group,
        fields: group.fields.map(field => {
            const worded = { ...field, ...ADMIN_WORDS[field.path] };
            return worded.kind === 'choice' && worded.path === 'style.tabs.style' ? { ...worded, automatic: 'Underline' } : worded;
        }),
    };
}

export const THEME_SECTIONS: FieldSection[] = [
    { ...sectionOf('colors'), groups: sectionOf('colors').groups.map(forAdmin) },
    {
        key: 'menu',
        label: 'Menu and top bar',
        intro: 'The menu down the side and the bar across the top. Left automatic, they look like the cards.',
        groups: [
            {
                title: 'Menu',
                fields: [
                    {
                        kind: 'choice', path: 'style.navigation.placement', label: 'Placement', automatic: 'Attached',
                        info: 'Attached fills the side of the page from top to bottom. Floating leaves a gap around the menu, like a card. On a phone it always slides in from the side.',
                        options: [{ value: 'attached', label: 'Attached' }, { value: 'floating', label: 'Floating' }],
                    },
                    {
                        kind: 'number', path: 'style.navigation.radius', label: 'Corner size', min: 0, max: 40,
                        info: 'How round the corners are, in pixels. 0 is square, and a higher number is rounder.',
                        shownWhen: manifest => manifest.style?.navigation?.placement === 'floating',
                    },
                    { kind: 'number', path: 'tokens.layout.sidebarWidth', label: 'Width', min: 200, max: 340, asText: true, info: 'How wide the menu is, in pixels. Long page names are cut off in a narrow one.' },
                    solidOnly(color('style.sidebar.fill', 'Fill', 'bgSurface')),
                    color('style.sidebar.text', 'Text', 'textSecondary'),
                    solidOnly(color('style.sidebar.border', 'Border', 'borderSubtle')),
                    color('style.sidebar.openFill', 'Fill of the open page', 'accentSoft'),
                    color('style.sidebar.openText', 'Text of the open page', 'accentText'),
                ],
            },
            {
                title: 'Top bar',
                fields: [
                    solidOnly(color('style.topBar.fill', 'Fill', 'bgSurface')),
                    color('style.topBar.text', 'Text', 'textPrimary'),
                    solidOnly(color('style.topBar.border', 'Line under it', 'borderSubtle')),
                ],
            },
        ],
    },
    {
        key: 'controls',
        label: 'Buttons, tabs and fields',
        intro: 'The shape and colors of what you click and type in. The main button of a page keeps the accent color.',
        groups: [
            forAdmin(groupOf('controls', 'Buttons')),
            forAdmin(groupOf('controls', 'Tabs')),
            {
                title: 'Fields',
                info: 'Boxes you type in, and lists you pick from.',
                fields: [
                    { kind: 'number', path: 'style.fields.radius', label: 'Corner size', min: 0, max: 40, info: 'How round the corners are, in pixels. 0 is square, and a higher number is rounder.' },
                    color('style.fields.fill', 'Fill', 'bgSurface'),
                    color('style.fields.text', 'Text', 'textPrimary'),
                    color('style.fields.border', 'Border', 'borderStrong'),
                ],
            },
            forAdmin(groupOf('controls', 'Corners of everything else')),
        ],
    },
    {
        key: 'layout',
        label: 'Size and cards',
        intro: 'How much fits on a page, and the edge of the cards that hold settings.',
        groups: [{
            fields: [
                {
                    kind: 'choice', path: 'style.page.size', label: 'Size of everything', automatic: 'Normal size',
                    info: 'Compact makes text, buttons and spacing a little smaller, so more fits on the page. Large makes them bigger and easier to read.',
                    options: [{ value: 'compact', label: 'Compact' }, { value: 'normal', label: 'Normal' }, { value: 'large', label: 'Large' }],
                },
                color('style.cards.border', 'Border of cards', 'borderSubtle'),
            ],
        }],
    },
    sectionOf('glass'),
];

export type ThemePictureSlot = 'canvas' | 'pageHeader';

export const THEME_PICTURE_SLOTS: PictureSlotInfo<ThemePictureSlot>[] = [
    { key: 'canvas', label: 'Every page', hint: 'Behind the cards on every admin page.' },
    { key: 'pageHeader', label: 'Page titles', hint: 'Behind the title at the top of each page. A wide, short picture works best.', isStrip: true },
];
