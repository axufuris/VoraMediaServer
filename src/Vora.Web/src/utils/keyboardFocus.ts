export function isKeyboardFocus(target: EventTarget): boolean {
    try {
        return (target as Element).matches(':focus-visible');
    } catch {
        return true;
    }
}
