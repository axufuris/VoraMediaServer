/** The part of a row a person sees: the room before its first item goes on under the menu. */
export function rowView(scroller: HTMLElement): { left: number; right: number; width: number } {
    const box = scroller.getBoundingClientRect();
    const left = box.left + (parseFloat(getComputedStyle(scroller).paddingLeft) || 0);
    return { left, right: box.right, width: box.right - left };
}

// Scrolls a horizontal row so `item` is in view, centring it when it starts
// off-screen. Only the row moves: scrollIntoView would also scroll the page to
// the row, which on a season page means jumping past the hero on arrival.
export function revealInRow(scroller: HTMLElement, item: HTMLElement): void {
    const row = rowView(scroller);
    const box = item.getBoundingClientRect();
    if (box.left >= row.left && box.right <= row.right) return;
    scroller.scrollLeft += box.left - row.left - (row.width - box.width) / 2;
}
