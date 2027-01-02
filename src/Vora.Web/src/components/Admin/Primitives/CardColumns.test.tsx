import { fireEvent, render, screen } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import CardColumns from './CardColumns';

const Card = ({ name, height }: { name: string; height: number }) => <div data-testid={name} data-height={height} />;
const style = (name: string) => screen.getByTestId(name).style;
const heightOf = (element: Element) => Number(element.getAttribute('data-height') ?? 0);

describe('CardColumns', () => {
    let width = 1600;

    beforeEach(() => {
        width = 1600;
        vi.spyOn(HTMLElement.prototype, 'clientWidth', 'get').mockImplementation(() => width);
        vi.spyOn(HTMLElement.prototype, 'offsetHeight', 'get').mockImplementation(function (this: HTMLElement) { return heightOf(this); });
        vi.spyOn(Element.prototype, 'getBoundingClientRect').mockImplementation(function (this: Element) { return new DOMRect(0, 0, 0, heightOf(this)); });
    });

    afterEach(() => vi.restoreAllMocks());

    it('puts each card right under the one above it and ends the columns level', () => {
        render(<CardColumns><Card name="general" height={300} /><Card name="folders" height={700} /><Card name="options" height={200} /></CardColumns>);

        expect(style('folders').gridColumn).toBe('2');
        expect(style('options').gridColumn).toBe('1');
        expect(style('options').marginTop).toBe('324px');
        expect(style('options').minHeight).toBe('376px');
        expect(style('folders').minHeight).toBe('700px');
    });

    it('leaves the last cards at their own height when asked', () => {
        render(<CardColumns levelEnds={false}><Card name="a" height={300} /><Card name="b" height={700} /></CardColumns>);

        expect(style('a').minHeight).toBe('');
    });

    it('stacks the cards on a narrow window', () => {
        width = 360;
        render(<CardColumns><Card name="a" height={300} /><Card name="b" height={700} /></CardColumns>);

        expect(style('b').gridColumn).toBe('1');
        expect(style('b').marginTop).toBe('324px');
    });

    it('keeps a card in its column once somebody is using the page', () => {
        const cards = (height: number) => <CardColumns><Card name="a" height={300} /><Card name="b" height={700} /><Card name="c" height={height} /></CardColumns>;
        const { rerender } = render(cards(200));
        fireEvent.pointerDown(screen.getByTestId('c'));
        rerender(cards(2000));

        expect(style('c').gridColumn).toBe('1');
        expect(style('b').gridColumn).toBe('2');
    });
});
