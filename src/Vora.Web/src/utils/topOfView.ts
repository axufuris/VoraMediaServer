/** Where what is in view starts in a scrolling page. The client's search bar floats over the top of it, and its scroll padding says how much of it. */
export function topOfView(scroller: Element): number {
    return scroller.getBoundingClientRect().top + roomAbove(scroller);
}

export function roomAbove(scroller: Element): number {
    return parseFloat(getComputedStyle(scroller).scrollPaddingTop) || 0;
}
