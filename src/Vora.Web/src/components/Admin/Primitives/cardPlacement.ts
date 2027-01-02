const MOST_WAYS_TO_TRY = 20_000;

export function columnsThatFit(width: number, cardWidth: number, gap: number, cards: number): number {
    if (width <= 0) return 1;
    return Math.max(1, Math.min(cards, Math.floor((width + gap) / (cardWidth + gap))));
}

/** The column of each card, so the columns end as level as they can. Cards keep their order within a column. */
export function placeCards(heights: number[], columns: number): number[] {
    if (columns <= 1) return heights.map(() => 0);
    return columns ** heights.length <= MOST_WAYS_TO_TRY ? mostLevel(heights, columns) : shortestFirst(heights, columns);
}

function shortestFirst(heights: number[], columns: number): number[] {
    const totals = Array<number>(columns).fill(0);
    return heights.map(height => {
        const column = totals.indexOf(Math.min(...totals));
        totals[column] += height;
        return column;
    });
}

function mostLevel(heights: number[], columns: number): number[] {
    const totals = Array<number>(columns).fill(0);
    const current: number[] = [];
    let best: number[] = [];
    let lowest = Infinity;

    const place = (index: number, used: number): void => {
        if (index === heights.length) {
            const score = totals.reduce((sum, total) => sum + total * total, 0);
            if (score < lowest) {
                lowest = score;
                best = [...current];
            }
            return;
        }
        for (let column = 0; column < Math.min(used + 1, columns); column++) {
            totals[column] += heights[index];
            current[index] = column;
            place(index + 1, Math.max(used, column + 1));
            totals[column] -= heights[index];
        }
    };
    place(0, 0);
    return best;
}
