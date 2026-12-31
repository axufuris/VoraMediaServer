import type { ControlColors, PictureSettings, PosterSize, TemplateStyle } from './types';

const POSTER_SCALE: Record<PosterSize, string> = { small: '0.8', medium: '1', large: '1.25' };

const px = (value: number | undefined) => (value === undefined ? undefined : `${value}px`);

function set(root: HTMLElement, name: string, value: string | undefined): void {
    if (value === undefined) root.style.removeProperty(`--vora-${name}`);
    else root.style.setProperty(`--vora-${name}`, value);
}

function mark(root: HTMLElement, name: string, value: string | undefined): void {
    if (value === undefined) root.removeAttribute(`data-vora-${name}`);
    else root.setAttribute(`data-vora-${name}`, value);
}

function applyControlColors(root: HTMLElement, control: 'button' | 'tab', colors: ControlColors | undefined): void {
    set(root, `${control}-fill`, colors?.fill);
    set(root, `${control}-text`, colors?.text);
    set(root, `${control}-border`, colors?.border);
    set(root, `${control}-highlight`, colors?.highlight);
    set(root, `${control}-highlight-text`, colors?.highlightText);
}

function buttonShape(buttons: TemplateStyle['buttons']): string | undefined {
    if (buttons?.shape === 'square') return '0px';
    if (buttons?.shape === 'pill') return 'var(--vora-radius-pill)';
    return px(buttons?.radius);
}

function tabShape(tabs: TemplateStyle['tabs']): string | undefined {
    if (tabs?.style === 'underline') return '0px';
    if (tabs?.style === 'filled') return px(tabs.radius) ?? 'var(--vora-radius-md)';
    return px(tabs?.radius);
}

const columns = (count: number | undefined) => (count === undefined ? undefined : `repeat(${count}, minmax(0, 1fr))`);

const scale = (size: PosterSize | undefined) => (size === undefined ? undefined : POSTER_SCALE[size]);

/**
 * Writes a template's `style` block as CSS variables and marks. A setting the
 * template leaves out is removed, so tokens.css falls back to the normal look.
 */
function applyPictureSize(root: HTMLElement, name: string, pictures: PictureSettings | undefined) {
    set(root, `${name}-scale-wide`, scale(pictures?.devices?.web?.pictureSize ?? pictures?.pictureSize));
    set(root, `${name}-scale-phone`, scale(pictures?.devices?.phone?.pictureSize ?? pictures?.pictureSize));
}

export function applyStyle(root: HTMLElement, style: TemplateStyle | undefined): void {
    const { buttons, tabs, cards, rows, grids, cast, extras, navigation, surfaces, fields, sidebar, topBar, page } = style ?? {};

    set(root, 'shape-button', buttonShape(buttons));
    applyControlColors(root, 'button', buttons);

    set(root, 'shape-tab', tabShape(tabs));
    applyControlColors(root, 'tab', tabs);
    mark(root, 'tabs', tabs?.style);

    set(root, 'shape-card', px(cards?.radius));
    set(root, 'card-border', cards?.border);
    set(root, 'card-highlight', cards?.highlight);
    mark(root, 'poster-titles', cards?.showTitles === false ? 'hidden' : undefined);

    set(root, 'row-spacing', px(rows?.spacing));
    set(root, 'row-scale-wide', scale(rows?.devices?.web?.posterSize ?? rows?.posterSize));
    set(root, 'row-scale-phone', scale(rows?.devices?.phone?.posterSize ?? rows?.posterSize));

    set(root, 'grid-scale-wide', scale(grids?.devices?.web?.posterSize ?? grids?.posterSize));
    set(root, 'grid-scale-phone', scale(grids?.devices?.phone?.posterSize ?? grids?.posterSize));
    set(root, 'grid-columns-wide', columns(grids?.devices?.web?.columns));
    set(root, 'grid-columns-phone', columns(grids?.devices?.phone?.columns));

    applyPictureSize(root, 'cast', cast);
    applyPictureSize(root, 'extras', extras);

    set(root, 'shape-field', px(fields?.radius));
    set(root, 'field-fill', fields?.fill);
    set(root, 'field-text', fields?.text);
    set(root, 'field-border', fields?.border);

    set(root, 'sidebar-fill', sidebar?.fill);
    set(root, 'sidebar-text', sidebar?.text);
    set(root, 'sidebar-border', sidebar?.border);
    set(root, 'sidebar-open-fill', sidebar?.openFill);
    set(root, 'sidebar-open-text', sidebar?.openText);
    mark(root, 'sidebar-text', sidebar?.text && 'own');

    set(root, 'top-bar-fill', topBar?.fill);
    set(root, 'top-bar-text', topBar?.text);
    set(root, 'top-bar-border', topBar?.border);
    mark(root, 'top-bar-text', topBar?.text && 'own');

    mark(root, 'size', page?.size === 'normal' ? undefined : page?.size);

    mark(root, 'nav', navigation?.placement);
    set(root, 'nav-radius', px(navigation?.radius));

    mark(root, 'look', surfaces?.look === 'solid' ? undefined : surfaces?.look);
}
