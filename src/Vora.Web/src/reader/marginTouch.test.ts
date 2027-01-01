import { watchMargins, type MarginActions } from './marginTouch';

describe('watchMargins', () => {
    const set = (changed: Partial<MarginActions> = {}) => {
        const container = document.createElement('div');
        container.getBoundingClientRect = () => ({ left: 100, top: 0, width: 1000, height: 500 }) as DOMRect;
        const actions = { scrolls: () => false, hasSelection: () => false, clearSelection: vi.fn(), tapped: vi.fn(), swiped: vi.fn(), scrolled: vi.fn(), ...changed } satisfies MarginActions;
        const stop = watchMargins(container, actions);
        const send = (type: string, x: number, y: number, pointerType = 'touch') => {
            const event = new MouseEvent(type, { clientX: x, clientY: y, button: 0, bubbles: true });
            container.firstElementChild?.dispatchEvent(Object.assign(event, { pointerId: 1, isPrimary: true, pointerType }));
        };
        return { container, actions, stop, send };
    };

    it('reports a tap as a share of the whole page', () => {
        const { actions, send } = set();
        send('pointerdown', 150, 250);
        send('pointerup', 152, 251);
        expect(actions.tapped).toHaveBeenCalledWith(0.05, 0.5);
        expect(actions.swiped).not.toHaveBeenCalled();
    });

    it('turns on a sideways swipe with a finger, but not on a downward one or with a mouse', () => {
        const { actions, send } = set();
        send('pointerdown', 1050, 250);
        send('pointerup', 900, 260);
        expect(actions.swiped).toHaveBeenCalledWith('right');
        send('pointerdown', 150, 100);
        send('pointerup', 160, 300);
        send('pointerdown', 150, 100, 'mouse');
        send('pointerup', 300, 100, 'mouse');
        expect(actions.swiped).toHaveBeenCalledTimes(1);
        expect(actions.tapped).not.toHaveBeenCalled();
    });

    it('ends a selection instead of tapping, and ignores a long press', () => {
        const { actions, send } = set({ hasSelection: () => true });
        send('pointerdown', 150, 100);
        send('pointerup', 150, 100);
        expect(actions.clearSelection).toHaveBeenCalledTimes(1);
        const now = vi.spyOn(Date, 'now').mockReturnValue(1000);
        send('pointerdown', 150, 100);
        now.mockReturnValue(1600);
        send('pointerup', 150, 100);
        now.mockRestore();
        expect(actions.clearSelection).toHaveBeenCalledTimes(1);
        expect(actions.tapped).not.toHaveBeenCalled();
    });

    it('scrolls a scrolling book with a finger or the wheel', () => {
        const { container, actions, send } = set({ scrolls: () => true });
        send('pointerdown', 150, 300);
        send('pointermove', 150, 280);
        send('pointermove', 150, 250);
        send('pointerup', 150, 250);
        expect(actions.scrolled.mock.calls).toEqual([[20], [30]]);
        expect(actions.tapped).not.toHaveBeenCalled();
        container.dispatchEvent(new WheelEvent('wheel', { deltaY: 100 }));
        expect(actions.scrolled).toHaveBeenLastCalledWith(100);
    });

    it('leaves nothing behind', () => {
        const { container, actions, stop } = set();
        stop();
        expect(container.childElementCount).toBe(0);
        container.dispatchEvent(new WheelEvent('wheel', { deltaY: 100 }));
        expect(actions.scrolled).not.toHaveBeenCalled();
    });
});
