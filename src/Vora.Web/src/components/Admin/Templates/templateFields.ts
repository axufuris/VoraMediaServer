import { HOLIDAY_PICTURES } from '../../../theme/holidayPictures';
import type { MainColor } from '../../../theme/templateColors';
import type { TemplateDevice, ThemeManifest, TokenColors } from '../../../theme/types';

interface FieldBase {
    path: string;
    label: string;
    hint?: string;
    info?: string;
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

/** One of several on and off settings of a block, or none of them. */
export interface FlagField extends FieldBase {
    kind: 'flag';
    options: { name: string; label: string }[];
    /** What none of them means. */
    automatic: string;
}

export interface TextField extends FieldBase {
    kind: 'text';
    maxLength: number;
    placeholder: string;
}

export type TemplateField = ColorField | NumberField | ChoiceField | FlagField | TextField;

export interface FieldGroup {
    title?: string;
    info?: string;
    fields: TemplateField[];
}

export interface FieldSection {
    key: string;
    label: string;
    intro: string;
    groups: FieldGroup[];
}

const color = (path: string, label: string, automatic?: keyof TokenColors, info?: string): ColorField => ({ kind: 'color', path, label, automatic, info });
const token = (name: keyof TokenColors, label: string, info?: string): ColorField => color(`tokens.colors.${name}`, label, undefined, info);
const main = (name: MainColor, label: string, hint: string): ColorField => ({ ...token(name, label), main: name, hint });

const hasGreeting = (manifest: ThemeManifest) => Boolean(manifest.style?.banner?.message);

const CORNER_INFO = 'How round the corners are, in pixels. 0 is square, and a higher number is rounder.';

const POSTER_SIZES = [{ value: 'small', label: 'Small' }, { value: 'medium', label: 'Medium' }, { value: 'large', label: 'Large' }];

const DEVICES: { key: TemplateDevice; label: string; columns: [number, number] }[] = [
    { key: 'tv', label: 'TV', columns: [3, 10] },
    { key: 'tablet', label: 'Tablet', columns: [3, 8] },
    { key: 'phone', label: 'Phone', columns: [2, 5] },
    { key: 'web', label: 'Web and desktop', columns: [3, 12] },
];

const posterSize = (path: string, automatic: string): ChoiceField => ({ kind: 'choice', path, label: 'Poster size', options: POSTER_SIZES, automatic, info: 'Medium is the normal size. Small is a fifth smaller, so more fit on the screen, and Large is a quarter bigger. A size set for one device below is used there instead.' });

const pictureSize = (kind: 'cast' | 'extras', device?: TemplateDevice): ChoiceField => ({
    kind: 'choice',
    path: device ? `style.${kind}.devices.${device}.pictureSize` : `style.${kind}.pictureSize`,
    label: kind === 'cast' ? 'Cast picture size' : 'Extras picture size',
    options: POSTER_SIZES,
    automatic: device ? 'Same as every device' : 'Medium',
    info: `${kind === 'cast' ? 'The people in Cast & Crew' : 'The trailers and other videos in Extras'} on a title page. ${device ? 'This is used on this kind of device instead of the size for every device.' : 'Medium is the normal size. A size set for one device below is used there instead.'}`,
});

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
                    token('bgRaised', 'Raised panels', 'Buttons, open menus and anything that sits on top of a panel.'),
                    token('bgSunken', 'Menu and sunken areas', 'The menu, and the empty space where a picture is still loading or missing.'),
                    token('bgOverlay', 'Behind a dialog', 'Covers the page while a dialog is open. Keep it partly see-through so the page still shows behind it.'),
                    token('borderSubtle', 'Thin lines', 'Lines between rows and around panels, buttons and posters.'),
                    token('borderStrong', 'Strong lines', 'Lines that have to stand out more, such as the edge of an open menu.'),
                    token('borderFocus', 'Line around a chosen field', 'The edge of a box or list while someone is using it.'),
                ],
            },
            {
                title: 'Text',
                fields: [
                    token('textSecondary', 'Second line of text', 'Descriptions and other text that is read after the title.'),
                    token('textMuted', 'Quiet text', 'Small details such as years, lengths and captions.'),
                    token('textDisabled', 'Turned-off text', "Things that can't be used right now, and the faintest details."),
                    token('textInverse', 'Text on a light fill', 'Text on top of a bright color, where the normal text color would be hard to read.'),
                ],
            },
            {
                title: 'Accent shades',
                fields: [
                    token('accentContrast', 'Text on the accent', 'Text on main buttons and on whatever has focus. Pick a color that is easy to read on the accent.'),
                    token('accentText', 'Accent-colored text', 'Links, highlighted words and the open page in the menu.'),
                    token('accentHover', 'Accent under the pointer', 'The main button while the mouse is over it.'),
                    token('accentActive', 'Accent while pressed', 'The main button while it is being pressed.'),
                    token('accentSoft', 'Soft accent fill', 'A light wash of the accent behind something that is chosen, such as the open tab.'),
                    token('accentSoftHover', 'Soft accent under the pointer', 'The edge of something chosen, and its fill while the mouse is over it.'),
                ],
            },
            {
                title: 'Status',
                fields: [
                    token('success500', 'Success', 'Marks that something worked or is ready.'), token('successSoft', 'Success fill'), token('successText', 'Success text'),
                    token('warning500', 'Warning', 'Marks that something needs a look.'), token('warningSoft', 'Warning fill'), token('warningText', 'Warning text'),
                    token('danger500', 'Danger', "Marks an error, or an action that can't be undone, such as Delete."), token('dangerSoft', 'Danger fill'), token('dangerText', 'Danger text'),
                    token('info500', 'Information', 'Marks a neutral note.'), token('infoSoft', 'Information fill'), token('infoText', 'Information text'),
                ],
            },
        ],
    },
    {
        key: 'glass',
        label: 'Glass',
        intro: 'Menus, dialogs and buttons can look like glass, with the page showing softly through them.',
        groups: [
            {
                fields: [
                    {
                        kind: 'choice', path: 'style.surfaces.look', label: 'Menus, dialogs and buttons', automatic: 'Solid',
                        info: 'Solid is a plain color. Frosted lets a blurred page show through, and Tinted does the same with some of the accent color mixed in. A device that cannot blur the page shows the background picture softly instead, so glass looks best with one.',
                        options: [{ value: 'solid', label: 'Solid' }, { value: 'frosted', label: 'Frosted glass' }, { value: 'tinted', label: 'Tinted glass' }],
                    },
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
                        info: 'Square has sharp corners, Rounded uses the corner size below, and Pill is round at both ends.',
                        options: [{ value: 'square', label: 'Square' }, { value: 'rounded', label: 'Rounded' }, { value: 'pill', label: 'Pill' }],
                    },
                    {
                        kind: 'number', path: 'style.buttons.radius', label: 'Corner size', min: 0, max: 40, info: CORNER_INFO,
                        shownWhen: m => (m.style?.buttons?.shape ?? 'rounded') === 'rounded',
                    },
                    color('style.buttons.fill', 'Fill', 'bgRaised', 'The color of an ordinary button. The main button of a page keeps the accent color.'),
                    color('style.buttons.text', 'Text', 'textPrimary'),
                    color('style.buttons.border', 'Border', 'borderSubtle'),
                    color('style.buttons.highlight', 'Fill with focus', 'accent500', 'The color of the button someone is on with a remote or keyboard.'),
                    color('style.buttons.highlightText', 'Text with focus', 'accentContrast', 'The text of the button someone is on with a remote or keyboard.'),
                ],
            },
            {
                title: 'Tabs',
                fields: [
                    {
                        kind: 'choice', path: 'style.tabs.style', label: 'Style', automatic: 'Pill',
                        info: 'How the open tab stands out. Pill and Filled put a color behind it, Underline draws a line under it.',
                        options: [{ value: 'pill', label: 'Pill' }, { value: 'filled', label: 'Filled' }, { value: 'underline', label: 'Underline' }],
                    },
                    {
                        kind: 'number', path: 'style.tabs.radius', label: 'Corner size', min: 0, max: 40, info: CORNER_INFO,
                        shownWhen: m => m.style?.tabs?.style !== 'underline',
                    },
                    color('style.tabs.fill', 'Fill of the open tab', 'accentSoft'),
                    color('style.tabs.text', 'Text of the open tab', 'accentText'),
                    color('style.tabs.border', 'Border or line of the open tab', 'accentSoftHover'),
                    color('style.tabs.highlight', 'Fill with focus', 'accent500', 'The color of the tab someone is on with a remote or keyboard. The open tab has its own colors above.'),
                    color('style.tabs.highlightText', 'Text with focus', 'accentContrast', 'The text of the tab someone is on with a remote or keyboard.'),
                ],
            },
            {
                title: 'Corners of everything else',
                info: CORNER_INFO,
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
        intro: 'How posters look, how big they are in rows and grids, and how many a grid shows across. Cast and Extras pictures have sizes of their own.',
        groups: [
            {
                title: 'Poster cards',
                fields: [
                    { kind: 'number', path: 'style.cards.radius', label: 'Corner size', min: 0, max: 32, info: CORNER_INFO },
                    color('style.cards.border', 'Border', 'borderSubtle', 'The thin line around every poster.'),
                    color('style.cards.highlight', 'Ring with focus', 'accent500', 'The line around the poster someone is on with a remote or keyboard.'),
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
            { title: 'Cast and Extras, on every device', fields: [pictureSize('cast'), pictureSize('extras')] },
            ...DEVICES.map<FieldGroup>(({ key, label, columns: [min, max] }) => ({
                title: label,
                fields: [
                    { ...posterSize(`style.rows.devices.${key}.posterSize`, 'Same as every device'), label: 'Poster size in rows', info: 'Rows are the lines of posters that scroll sideways, such as those on Home. This is used on this kind of device instead of the size for every device.' },
                    { ...posterSize(`style.grids.devices.${key}.posterSize`, 'Same as every device'), label: 'Poster size in grids', info: 'Grids are the full pages of posters, such as a library. This is used on this kind of device instead of the size for every device.' },
                    { kind: 'number', path: `style.grids.devices.${key}.columns`, label: 'Posters across a grid', min, max, hint: 'Sets the size of the posters too.' },
                    pictureSize('cast', key),
                    pictureSize('extras', key),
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
                    kind: 'choice', path: 'style.navigation.placement', label: 'Placement', automatic: 'Attached',
                    info: 'Attached fills the side of the screen from top to bottom. Floating leaves a gap around the menu, like a card. On phones and tablets it is always attached.',
                    options: [{ value: 'attached', label: 'Attached' }, { value: 'floating', label: 'Floating' }],
                },
                {
                    kind: 'choice', path: 'style.navigation.size', label: 'Size', automatic: 'Each app’s own',
                    info: 'With names shows an icon and a name for each page. Icons only keeps the menu narrow on the web and on a TV even while you use it, and shows the name beside the icon you are on. For a menu that opens when you go to it, pick Shrinks to icons below instead. Left automatic, each person can open or fold the menu on the web, and on a TV it opens over the page when the remote is on it. Phones and tablets hide the menu until its button is tapped.',
                    options: [{ value: 'full', label: 'With names' }, { value: 'icons', label: 'Icons only, never opens' }],
                },
                {
                    kind: 'flag', path: 'style.navigation', label: 'When not in use', automatic: 'Always there',
                    info: 'Shrinks to icons keeps only the icons at the side, and the menu opens over the page with its names while someone uses it. On the web that is the mouse, the keyboard or its button. A TV menu already does this unless its size is With names. It does nothing when the size is Icons only. Hidden takes the menu off the screen, so pages use its space, and it slides in from the side when someone goes to it. On a TV that is moving left past the first item, or pressing Back. On the web it is the small handle at the left edge, by mouse, tap or keyboard. Not used on iPhone, iPad and Apple TV, which keep the menu Apple draws.',
                    options: [{ name: 'autoCollapse', label: 'Shrinks to icons' }, { name: 'autoHide', label: 'Hidden' }],
                },
                {
                    kind: 'number', path: 'style.navigation.radius', label: 'Corner size', min: 0, max: 40, info: CORNER_INFO,
                    shownWhen: m => m.style?.navigation?.placement === 'floating',
                },
            ],
        }],
    },
    {
        key: 'extras',
        label: 'Holiday extras',
        intro: 'Small touches for a holiday or an occasion. Leave them empty for none.',
        groups: [
            {
                title: 'Greeting',
                fields: [
                    {
                        kind: 'text', path: 'style.banner.message', label: 'Message', maxLength: 40, placeholder: 'None',
                        info: 'A short line on Home, with the picture chosen for the logo beside it. On the web it sits beside the profile button, or above the tabs in a narrow window. On other devices it is at the top of Home.',
                    },
                    { ...color('style.banner.fill', 'Fill', 'bgRaised'), shownWhen: hasGreeting },
                    { ...color('style.banner.text', 'Text', 'accentText'), shownWhen: hasGreeting },
                ],
            },
            {
                title: 'Logo',
                fields: [
                    {
                        kind: 'choice', path: 'style.logo.picture', label: 'Picture on the logo', automatic: 'None',
                        info: 'Sits on the V of the Vora logo, wherever an app shows it.',
                        options: Object.entries(HOLIDAY_PICTURES).map(([value, { label }]) => ({ value, label })),
                    },
                    color('style.logo.color', 'Color of the V', 'accent500'),
                ],
            },
        ],
    },
];

export const PICTURE_SLOTS = [
    { key: 'canvas', label: 'Every page', hint: 'Behind Home, libraries and search.' },
    { key: 'titlePage', label: 'Title pages', hint: 'Behind a movie, show or season. Without one, the picture for every page is used.' },
    { key: 'loginCanvas', label: 'Sign-in', hint: 'Behind the sign-in and choose-a-profile pages.' },
] as const;

export type PictureSlot = typeof PICTURE_SLOTS[number]['key'];
