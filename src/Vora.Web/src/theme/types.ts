export interface TokenColors {
    bgCanvas: string;
    bgSurface: string;
    bgRaised: string;
    bgSunken: string;
    bgOverlay: string;

    borderSubtle: string;
    borderStrong: string;
    borderFocus: string;

    textPrimary: string;
    textSecondary: string;
    textMuted: string;
    textDisabled: string;
    textInverse: string;

    accent500: string;
    accentHover: string;
    accentActive: string;
    accentSoft: string;
    accentSoftHover: string;
    accentText: string;
    accentContrast: string;

    success500: string;
    successSoft: string;
    successText: string;

    warning500: string;
    warningSoft: string;
    warningText: string;

    danger500: string;
    dangerSoft: string;
    dangerText: string;

    info500: string;
    infoSoft: string;
    infoText: string;
}

export interface TokenTypography {
    fontSans: string;
    fontMono: string;
}

export interface TokenRadii {
    sm: string;
    md: string;
    lg: string;
    xl: string;
    pill: string;
}

export interface TokenShadows {
    sm: string;
    md: string;
    lg: string;
    overlay: string;
}

export interface TokenMotion {
    durationFast: string;
    durationMed: string;
    easeOut: string;
}

export interface TokenLayout {
    topbarHeight: string;
    sidebarWidth: string;
    sidebarRailWidth: string;
}

/**
 * Skeleton shimmer hi-tone color. Sits between bgSunken and the next-step-up so
 * the wave reads cleanly on both light and dark themes.
 */
export interface TokenMisc {
    skeletonShimmer: string;
    /** Used to render a soft accent halo behind focused inputs (`box-shadow`). */
    accentFocusRing: string;
}

export interface TokenSet {
    colors: TokenColors;
    typography: TokenTypography;
    radii: TokenRadii;
    shadows: TokenShadows;
    motion: TokenMotion;
    layout: TokenLayout;
    misc: TokenMisc;
}

/**
 * A single background slot.
 *   image     — Asset URL. Either an https:// URL, a data:image/... URL, or a
 *               relative path inside the theme bundle (resolved by the loader
 *               against `<themeBaseUrl>/assets/...`).
 *   opacity   — 0–1. Applied to the image layer via the tint overlay.
 *   position  — Background-position keyword/syntax.
 *   size      — Background-size keyword. Defaults to 'cover'.
 *   tint      — Overlay color applied on top of the image as a constant linear
 *               gradient so text on top stays legible regardless of image
 *               contents. Use rgba() with the desired alpha.
 *   blendMode — CSS background-blend-mode. Optional.
 */
export interface BackgroundSlot {
    image: string;
    opacity?: number;
    position?: string;
    size?: 'cover' | 'contain' | 'auto' | string;
    tint?: string;
    blendMode?: string;
}

export interface ThemeBackgrounds {
    /** Whole-app canvas behind every admin page. */
    canvas?: BackgroundSlot | null;
    /** PageHeader strip — per-page banner. */
    pageHeader?: BackgroundSlot | null;
    /** Behind movie, show and season pages. Client templates only; without it they use `canvas`. */
    titlePage?: BackgroundSlot | null;
    /** Login / register / profile-pick canvas. Optional, only used by client templates. */
    loginCanvas?: BackgroundSlot | null;
}

export type PosterSize = 'small' | 'medium' | 'large';
export type LogoPicture = 'santa-hat' | 'pumpkin' | 'easter-egg' | 'fireworks' | 'shamrock' | 'leaf' | 'heart' | 'star';
export type SurfaceLook = 'solid' | 'frosted' | 'tinted';
export type TemplateDevice = 'phone' | 'tablet' | 'tv' | 'web';

export interface ControlColors {
    /** The normal button, or the open tab. A primary button keeps the accent colors. */
    fill?: string;
    text?: string;
    border?: string;
    /** The fill while the control has focus. */
    highlight?: string;
    highlightText?: string;
}

export interface PictureSettings {
    pictureSize?: PosterSize;
    devices?: Partial<Record<TemplateDevice, { pictureSize?: PosterSize }>>;
}

/**
 * Shapes, sizes and navigation, as plain choices and numbers every client can
 * read. Sizes are in pixels. The server rejects a wrong choice and brings a
 * number back into its range, so a client can use what it gets.
 */
export interface TemplateStyle {
    buttons?: ControlColors & { shape?: 'square' | 'rounded' | 'pill'; radius?: number };
    tabs?: ControlColors & { style?: 'pill' | 'filled' | 'underline'; radius?: number };
    cards?: { radius?: number; border?: string; highlight?: string; showTitles?: boolean };
    rows?: { posterSize?: PosterSize; spacing?: number; devices?: Partial<Record<TemplateDevice, { posterSize?: PosterSize }>> };
    grids?: { posterSize?: PosterSize; devices?: Partial<Record<TemplateDevice, { posterSize?: PosterSize; columns?: number }>> };
    /** The people in a Cast & Crew row. */
    cast?: PictureSettings;
    /** The videos in an Extras row. */
    extras?: PictureSettings;
    navigation?: { placement?: 'attached' | 'floating'; size?: 'full' | 'icons'; radius?: number; autoHide?: boolean; autoCollapse?: boolean };
    /** Admin themes only, down to `page`. */
    fields?: { radius?: number; fill?: string; text?: string; border?: string };
    sidebar?: { fill?: string; text?: string; border?: string; openFill?: string; openText?: string };
    topBar?: { fill?: string; text?: string; border?: string };
    page?: { size?: 'compact' | 'normal' | 'large' };
    /** What menus, dialogs and buttons are made of. */
    surfaces?: { look?: SurfaceLook };
    /** A short greeting on Home. */
    banner?: { message?: string; fill?: string; text?: string };
    logo?: { picture?: LogoPicture; color?: string };
}

export type PartialTokenSet = { [Group in keyof TokenSet]?: Partial<TokenSet[Group]> };

export type PartialThemeManifest = Omit<ThemeManifest, 'tokens'> & { tokens: PartialTokenSet };

export interface ThemeManifest {
    /** Stable identifier; used as the key when persisting the active theme. */
    id: string;
    /** Human-readable name shown in the picker. */
    name: string;
    /** SemVer string. */
    version: string;
    /** Optional author / publisher attribution. */
    author?: string;
    /** Optional one-line description for the picker. */
    description?: string;
    /** Optional preview image URL for the picker. Same sanitization rules as backgrounds. */
    preview?: string;
    /**
     * Optional parent theme id. Token/background values omitted in this manifest
     * fall back to the parent's, or to Vora Cinema's (Vora Dark's for an admin theme)
     * when this is not set. Only built-in ones can be parents.
     */
    extends?: string;

    tokens: TokenSet;
    backgrounds?: ThemeBackgrounds;
    style?: TemplateStyle;

    /**
     * Optional base URL used to resolve relative `image` paths inside backgrounds.
     * Phase 3 themes loaded from plugins set this to the plugin's asset endpoint.
     * Phase 2 built-in themes don't set this (they use absolute https:// or data: URLs).
     */
    assetsBaseUrl?: string;
}
