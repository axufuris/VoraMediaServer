// The order Vora's server sends live TV channels in (ChannelNumbers.Compare):
// numbers compared part by part on the dot, so 2.1 < 2.2 < 2.10 < 4.1 < 10,
// a number before no number, and two channels without one as equal.

function parts(number: string | null | undefined): number[] | null {
    if (!number) return null;
    const pieces = number.split('.');
    if (pieces.some(piece => !/^\d+$/.test(piece))) return null;
    return pieces.map(piece => Number.parseInt(piece, 10));
}

export function compareChannelNumbers(a: string | null | undefined, b: string | null | undefined): number {
    const x = parts(a);
    const y = parts(b);
    if (!x) return y ? 1 : 0;
    if (!y) return -1;
    for (let i = 0; i < Math.min(x.length, y.length); i++) {
        if (x[i] !== y[i]) return x[i] - y[i];
    }
    return x.length - y.length;
}
