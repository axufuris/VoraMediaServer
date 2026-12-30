import type { MainColor } from '../../../theme/templateColors';
import type { TemplateDevice, ThemeManifest, TokenColors } from '../../../theme/types';

interface FieldBase {
    path: string;
    label: string;
    hint?: string;
    shownWhen?: (manifest: ThemeManifest) => boolean;
}

export interface ColorField extends FieldBase {
    kind: 'color';
    /** The color to start from when one is first chosen. */
    automatic?: keyof TokenColors;
    main?: MainColor;
}

export interface NumberField extends FieldBase {
    kind: 'number';
    min: number;
    max: number;
    /** Stored as text such as "10px". */
    asText?: boolean;
}

export interface ChoiceField extends FieldBase {
    kind: 'choice';
    options: { value: string | boolean; label: string }[];
    /** What not choosing means. */
    automatic: string;
}

export type TemplateField = ColorField | NumberField | ChoiceField;

export interface FieldGroup {
    title?: string;
    fields: TemplateField[];
}

export interface FieldSection {
    key: string;
    label: string;
    intro: string;
    groups: FieldGroup[];
}

const color = (path: string, label: string, automatic?: keyof TokenColors, hint?: string): ColorField => ({ kind: 'color', path, label, automatic, hint });
const token = (name: keyof TokenColors, label: string): ColorField => color(`tokens.colors.${name}`, label);
const main = (name: MainColor, label: string, hint: string): ColorField => ({ ...token(name, label), main: name, hint });

const POSTER_SIZES = [{ value: 'small', label: 'Small' }, { value: 'medium', label: 'Medium' }, { value: 'large', label: 'Large' }];

const DEVICES: { key: TemplateDevice; label: string; columns: [number, number] }[] = [
    { key: 'tv', label: 'TV', columns: [3, 10] },
    { key: 'tablet', label: 'Tablet', columns: [3, 8] },
    { key: 'phone', label: 'Phone', columns: [2, 5] },
    { key: 'web', label: 'Web and desktop', columns: [3, 12] },
];

const posterSize = (path: string, automatic: string): ChoiceField => ({ kind: 'choice', path, label: 'Poster size', options: POSTER_SIZES, automatic });

export const FIELD_SECTIONS: FieldSection[] = [
    {
        key: 'colors',
        label: 'Colors',
        intro: 'Pick the four main colors and the rest follow. Any of them can be changed on its own below.',
        groups: [
            {
                title: 'Main colors',
                fields: [
                    main('bgCanvas', 'Background', 'Behind everything.'),
                    main('bgSurface', 'Panels', 'Cards, menus and dialogs.'),
                    main('textPrimary', 'Text', 'Titles and names. Quieter text is mixed from it.'),
                    main('accent500', 'Accent', 'Main buttons, progress bars and what has focus.'),
                ],
            },
            {
                title: 'Backgrounds and lines',
                fields: [
                    token('bgRaised', 'Raised panels'),
                    token('bgSunken', 'Menu and sunken areas'),
                    token('bgOverlay', 'Behind a dialog'),
                    token('borderSubtle', 'Thin lines'),
                    token('borderStrong', 'Strong lines'),
                    token('borderFocus', 'Line around a chosen field'),
                ],
            },
            {
                title: 'Text',
                fields: [
                    token('textSecondary', 'Second line of text'),
                    token('textMuted', 'Quiet text'),
                    token('textDisabled', 'Turned-off text'),
                    token('textInverse', 'Text on a light fill'),
                ],
            },
            {
                title: 'Accent shades',
                fields: [
                    token('accentContrast', 'Text on the accent'),
                    token('accentText', 'Accent-colored text'),
                    token('accentHover', 'Accent under the pointer'),
                    token('accentActive', 'Accent while pressed'),
                    token('accentSoft', 'Soft accent fill'),
                    token('accentSoftHover', 'Soft accent under the pointer'),
                ],
            },
            {
                title: 'Status',
                fields: [
                    token('success500', 'Success'), token('successSoft', 'Success fill'), token('successText', 'Success text'),
                    token('warning500', 'Warning'), token('warningSoft', 'Warning fill'), token('warningText', 'Warning text'),
                    token('danger500', 'Danger'), token('dangerSoft', 'Danger fill'), token('dangerText', 'Danger text'),
                    token('info500', 'Information'), token('infoSoft', 'Information fill'), token('infoText', 'Information text'),
                ],
            },
        ],
    },
    {
        key: 'controls',
        label: 'Buttons and tabs',
        intro: 'The shape and colors of buttons and tabs. The main button of a page keeps the accent color.',
        groups: [
            {
                title: 'Buttons',
                fields: [
                    {
                        kind: 'choice', path: 'style.buttons.shape', label: 'Shape', automatic: 'Rounded',
                        options: [{ value: 'square', label: 'Square' }, { value: 'rounded', label: 'Rounded' }, { value: 'pill', label: 'Pill' }],
                    },
                    {
                        kind: 'number', path: 'style.buttons.radius', label: 'Corner size', min: 0, max: 40,
                        shownWhen: m => (m.style?.buttons?.shape ?? 'rounded') === 'rounded',
                    },
                    color('style.buttons.fill', 'Fill', 'bgRaised'),
                    color('style.buttons.text', 'Text', 'textPrimary'),
                    color('style.buttons.border', 'Border', 'borderSubtle'),
                    color('style.buttons.highlight', 'Fill with focus', 'accent500'),
                    color('style.buttons.highlightText', 'Text with focus', 'accentContrast'),
                ],
            },
            {
                title: 'Tabs',
                fields: [
                    {
                        kind: 'choice', path: 'style.tabs.style', label: 'Style', automatic: 'Pill',
                        options: [{ value: 'pill', label: 'Pill' }, { value: 'filled', label: 'Filled' }, { value: 'underline', label: 'Underline' }],
                    },
                    {
                        kind: 'number', path: 'style.tabs.radius', label: 'Corner size', min: 0, max: 40,
                        shownWhen: m => m.style?.tabs?.style !== 'underline',
                    },
                    color('style.tabs.fill', 'Fill of the open tab', 'accentSoft'),
                    color('style.tabs.text', 'Text of the open tab', 'accentText'),
                    color('style.tabs.border', 'Border or line of the open tab', 'accentSoftHover'),
                    color('style.tabs.highlight', 'Fill with focus', 'accent500'),
                    color('style.tabs.highlightText', 'Text with focus', 'accentContrast'),
                ],
            },
            {
                title: 'Corners of everything else',
                fields: [
                    { kind: 'number', path: 'tokens.radii.sm', label: 'Badges', min: 0, max: 40, asText: true },
                    { kind: 'number', path: 'tokens.radii.md', label: 'Fields and small controls', min: 0, max: 40, asText: true },
                    { kind: 'number', path: 'tokens.radii.lg', label: 'Panels', min: 0, max: 40, asText: true },
                    { kind: 'number', path: 'tokens.radii.xl', label: 'Dialogs', min: 0, max: 40, asText: true },
                ],
            },
        ],
    },
    {
        key: 'posters',
        label: 'Posters',
        intro: 'How posters look, how big they are in rows and grids, and how many a grid shows across.',
        groups: [
            {
                title: 'Poster cards',
                fields: [
                    { kind: 'number', path: 'style.cards.radius', label: 'Corner size', min: 0, max: 32 },
                    color('style.cards.border', 'Border', 'borderSubtle'),
                    color('style.cards.highlight', 'Ring with focus', 'accent500'),
                    {
                        kind: 'choice', path: 'style.cards.showTitles', label: 'Titles under posters', automatic: 'Shown',
                        options: [{ value: true, label: 'Shown' }, { value: false, label: 'Hidden' }],
                        hint: 'A poster without a picture always keeps its title.',
                    },
                ],
            },
            {
                title: 'Rows, on every device',
                fields: [posterSize('style.rows.posterSize', 'Medium'), { kind: 'number', path: 'style.rows.spacing', label: 'Space between posters', min: 4, max: 40 }],
            },
            { title: 'Grids, on every device', fields: [posterSize('style.grids.posterSize', 'Medium')] },
            ...DEVICES.map<FieldGroup>(({ key, label, columns: [min, max] }) => ({
                title: label,
                fields: [
                    { ...posterSize(`style.rows.devices.${key}.posterSize`, 'Same as every device'), label: 'Poster size in rows' },
                    { ...posterSize(`style.grids.devices.${key}.posterSize`, 'Same as every device'), label: 'Poster size in grids' },
                    { kind: 'number', path: `style.grids.devices.${key}.columns`, label: 'Posters across a grid', min, max, hint: 'Sets the size of the posters too.' },
                ],
            })),
        ],
    },
    {
        key: 'navigation',
        label: 'Menu',
        intro: 'The menu down the side. iPhone, iPad and Apple TV keep the menu Apple draws.',
        groups: [{
            fields: [
                {
                    kind: 'choice', path: 'style.navigation.placement', label: 'Placement', automatic: 'Attached to the edge',
                    options: [{ value: 'attached', label: 'Attached' }, { value: 'floating', label: 'Floating' }],
                },
                {
                    kind: 'choice', path: 'style.navigation.size', label: 'Size', automatic: 'What each app normally does',
                    options: [{ value: 'full', label: 'With names' }, { value: 'icons', label: 'Icons only' }],
                },
                {
                    kind: 'number', path: 'style.navigation.radius', label: 'Corner size', min: 0, max: 40,
                    shownWhen: m => m.style?.navigation?.placement === 'floating',
                },
            ],
        }],
    },
];

export const PICTURE_SLOTS = [
    { key: 'canvas', label: 'Every page', hint: 'Behind Home, libraries and search.' },
    { key: 'titlePage', label: 'Title pages', hint: 'Behind a movie, show or season. Without one, the picture for every page is used.' },
    { key: 'loginCanvas', label: 'Sign-in', hint: 'Behind the sign-in and choose-a-profile pages.' },
] as const;

export type PictureSlot = typeof PICTURE_SLOTS[number]['key'];
