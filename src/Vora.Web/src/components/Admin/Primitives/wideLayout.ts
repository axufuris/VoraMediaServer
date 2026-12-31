/** Cards side by side, as many as fit. A few cards share the whole width. */
export const CARD_COLUMNS = 'grid grid-cols-[repeat(auto-fit,minmax(min(100%,48rem),1fr))] items-start gap-6';

/** The same columns for short rows, such as a list of titles with a button each. */
export const ROW_COLUMNS = 'grid grid-cols-[repeat(auto-fit,minmax(min(100%,36rem),1fr))] gap-3';

/** Added to a tile grid with its own columns for normal windows, so more tiles fit across a wide one. */
export const MORE_TILES = 'min-[112.5rem]:grid-cols-5 min-[168.75rem]:grid-cols-8';

/** The same for tiles with more on them, such as a poster with text and buttons. */
export const MORE_CARDS = 'min-[112.5rem]:grid-cols-4 min-[168.75rem]:grid-cols-6';
