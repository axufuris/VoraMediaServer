import { between, blur, linear, radial, rng, round } from './kit.mjs';

const canvas = (width, height, defs, body) => `
<svg xmlns="http://www.w3.org/2000/svg" width="${width}" height="${height}" viewBox="0 0 ${width} ${height}">
    <defs>
        ${defs}
        <filter id="grain" x="0" y="0" width="100%" height="100%"><feTurbulence type="fractalNoise" baseFrequency="0.85" numOctaves="2" seed="7"/><feColorMatrix type="saturate" values="0"/></filter>
    </defs>
    ${body}
    <rect width="${width}" height="${height}" filter="url(#grain)" opacity="0.07" style="mix-blend-mode:overlay"/>
</svg>`;

const stars = (rand, count, width, height) => Array.from({ length: count }, () =>
    `<circle cx="${round(between(rand, 0, width))}" cy="${round(between(rand, 0, height))}" r="${round(between(rand, 0.8, 2.6))}" fill="#fff" opacity="${round(between(rand, 0.2, 0.9))}"/>`).join('');

const ripples = (rand, count, { cx, spread, top, bottom, color, opacity = 0.6 }) => Array.from({ length: count }, (_, index) => {
    const depth = index / count;
    const y = top + (bottom - top) * depth ** 1.25;
    const length = between(rand, 0.25, 1) * spread * (0.35 + depth);
    const x = cx + between(rand, -0.5, 0.5) * spread * (0.3 + depth * 0.8);
    return `<rect x="${round(x - length / 2)}" y="${round(y)}" width="${round(length)}" height="${round(2 + depth * 7)}" rx="4" fill="${color}" opacity="${round(opacity * between(rand, 0.35, 1) * 100) / 100}"/>`;
}).join('');

const hills = (rand, { width, base, height, steps, color }) => {
    const step = width / steps;
    let path = `M0 ${base}`;
    let y = base - height * between(rand, 0.3, 0.8);
    path += ` L0 ${round(y)}`;
    for (let index = 1; index <= steps; index++) {
        const next = base - height * between(rand, 0.25, 1);
        const x = index * step;
        path += ` C${round(x - step / 2)} ${round(y)} ${round(x - step / 2)} ${round(next)} ${round(x)} ${round(next)}`;
        y = next;
    }
    return `<path d="${path} L${width} ${base} Z" fill="${color}"/>`;
};

const windows = (rand, { x, y, columns, rows, dx, dy, w, h, lit = 0.8, color = '#ffd48a' }) => {
    let out = '';
    for (let row = 0; row < rows; row++) {
        for (let column = 0; column < columns; column++) {
            const on = rand() < lit;
            out += `<rect x="${round(x + column * dx)}" y="${round(y + row * dy)}" width="${w}" height="${h}" rx="2" fill="${on ? color : '#1a1636'}" opacity="${on ? round(between(rand, 0.75, 1)) : 0.8}"/>`;
        }
    }
    return out;
};

const text = (content, { x, y, size, font, color, spacing = 0, weight = 400, opacity = 1 }) =>
    `<text x="${x + spacing / 2}" y="${y}" text-anchor="middle" font-family="${font}" font-size="${size}" font-weight="${weight}" letter-spacing="${spacing}" fill="${color}" opacity="${opacity}">${content}</text>`;

const ferry = (rand, light) => `
    <path d="M-330 0 L330 0 L292 74 Q286 86 270 86 L-262 86 Q-280 86 -288 74 Z" fill="#0c0920"/>
    <path d="M-322 14 L322 14 L318 24 L-317 24 Z" fill="${light}" opacity="0.55"/>
    <path d="M-268 0 L-268 -58 L262 -58 L280 0 Z" fill="#15102f"/>
    <path d="M-226 -58 L-226 -110 L196 -110 L214 -58 Z" fill="#1c153c"/>
    <path d="M78 -110 L84 -150 L170 -150 L184 -110 Z" fill="#241b4a"/>
    <path d="M-120 -110 L-112 -196 L-52 -196 L-48 -110 Z" fill="#0c0920"/>
    <path d="M-114 -176 L-51 -176 L-50 -158 L-116 -158 Z" fill="${light}"/>
    <path d="M126 -150 V-214 M-226 -58 V-150 M262 -58 V-110" stroke="#0c0920" stroke-width="6"/>
    ${windows(rand, { x: -248, y: -42, columns: 17, rows: 1, dx: 30, w: 20, h: 24, dy: 0, lit: 0.88 })}
    ${windows(rand, { x: -208, y: -94, columns: 13, rows: 1, dx: 31, w: 20, h: 20, dy: 0, lit: 0.8 })}
    ${windows(rand, { x: 92, y: -140, columns: 4, rows: 1, dx: 20, w: 15, h: 16, dy: 0, lit: 1 })}
    <circle cx="126" cy="-216" r="8" fill="#ff7a6b"/><circle cx="126" cy="-216" r="26" fill="#ff7a6b" opacity="0.25"/>`;

const smoke = (rand, { x, y, count, drift, rise, color }) => Array.from({ length: count }, (_, index) => {
    const along = index / count;
    return `<circle cx="${round(x - drift * along + between(rand, -12, 12))}" cy="${round(y - rise * along ** 0.7 + between(rand, -8, 8))}" r="${round(16 + along * 58)}" fill="${color}" opacity="${round((0.34 - along * 0.28) * 100) / 100}"/>`;
}).join('');

function harborLights() {
    const rand = rng('harbor-lights');
    const horizon = 905;
    const house = (x, w, h, color) => `
        <path d="M${x} ${horizon} V${horizon - h} L${x + w / 2} ${horizon - h - w * 0.42} L${x + w} ${horizon - h} V${horizon} Z" fill="${color}"/>
        ${windows(rand, { x: x + w * 0.2, y: horizon - h + 8, columns: 2, rows: Math.max(1, Math.floor(h / 40)), dx: w * 0.36, dy: 34, w: round(w * 0.22), h: 18, lit: 0.72 })}`;
    let town = '';
    for (let x = 470; x < 1000;) {
        const w = between(rand, 48, 80);
        town += house(round(x), round(w), round(between(rand, 44, 128)), rand() < 0.5 ? '#0d2440' : '#12304f');
        x += w * 0.94;
    }
    const lampX = 262;
    const lampY = 440;
    return canvas(1000, 1500,
        linear('sky', [[0, '#071a35'], [0.42, '#1d4e89'], [0.76, '#e58a5b'], [1, '#ffd19a']])
        + linear('sea', [[0, '#c97a5a'], [0.12, '#2f5f8d'], [0.5, '#0e2c4f'], [1, '#050f20']])
        + linear('tower', [[0, '#b9c4cf'], [0.45, '#fff6ea'], [1, '#5c6f86']], [0, 0, 1, 0])
        + linear('beam', [[0, '#fff1c4', 0.85], [1, '#fff1c4', 0]], [0, 0, 1, 0])
        + linear('beamBack', [[0, '#fff1c4', 0], [1, '#fff1c4', 0.7]], [0, 0, 1, 0])
        + linear('foot', [[0, '#030a17', 0], [1, '#030a17', 0.92]])
        + radial('lamp', [[0, '#fffbe8'], [0.25, '#ffe39a', 0.8], [1, '#ffcf70', 0]])
        + blur('soft', 7),
        `<rect width="1000" height="${horizon}" fill="url(#sky)"/>
        ${stars(rand, 90, 1000, 430)}
        ${hills(rand, { width: 1000, base: horizon, height: 170, steps: 5, color: '#2c4f78' })}
        ${hills(rand, { width: 1000, base: horizon, height: 96, steps: 7, color: '#1b3b61' })}
        ${town}
        <rect y="${horizon}" width="1000" height="${1500 - horizon}" fill="url(#sea)"/>
        ${ripples(rand, 24, { cx: 735, spread: 420, top: horizon + 8, bottom: 1115, color: '#ffc985', opacity: 0.55 })}
        ${ripples(rand, 12, { cx: lampX, spread: 230, top: horizon + 90, bottom: 1115, color: '#fff0c2', opacity: 0.5 })}
        <path d="M${lampX} ${lampY - 12} L1060 210 V470 L${lampX} ${lampY + 12} Z" fill="url(#beam)" filter="url(#soft)"/>
        <path d="M${lampX} ${lampY - 9} L-60 350 V500 L${lampX} ${lampY + 9} Z" fill="url(#beamBack)" filter="url(#soft)"/>
        <path d="M0 1010 L0 880 Q70 838 150 850 Q250 826 350 856 Q440 868 500 930 Q540 968 610 1002 Q300 1040 0 1010 Z" fill="#071629"/>
        <path d="M216 852 L232 490 H292 L308 852 Z" fill="url(#tower)"/>
        <path d="M228 588 L296 588 L299 660 L225 660 Z M221 734 L303 734 L306 806 L218 806 Z" fill="#c8472f"/>
        <rect x="214" y="474" width="96" height="18" rx="4" fill="#0b1d34"/>
        <rect x="236" y="406" width="52" height="68" fill="#ffe7a8"/>
        <path d="M236 406 V474 M253 406 V474 M271 406 V474 M288 406 V474" stroke="#0b1d34" stroke-width="5"/>
        <path d="M226 408 Q262 346 298 408 Z" fill="#c8472f"/><path d="M262 372 V336" stroke="#0b1d34" stroke-width="6"/>
        <circle cx="${lampX}" cy="${lampY}" r="150" fill="url(#lamp)"/>
        <path d="M96 852 V792 L142 758 L188 792 V852 Z" fill="#0d2440"/><rect x="126" y="800" width="30" height="28" rx="3" fill="#ffd48a"/>
        <g transform="translate(690 1042)"><path d="M-74 0 H78 L54 34 H-54 Z" fill="#071629"/><path d="M-4 -6 V-150 L66 -10 Z" fill="#f4e3cc"/><path d="M-12 -8 V-122 L-60 -10 Z" fill="#d9a78a"/></g>
        <rect y="1050" width="1000" height="450" fill="url(#foot)"/>
        ${text('HARBOR', { x: 500, y: 1262, size: 190, font: 'Bebas Neue', color: '#fff4e2', spacing: 18 })}
        ${text('LIGHTS', { x: 500, y: 1418, size: 190, font: 'Bebas Neue', color: '#ffc178', spacing: 30 })}`);
}

const nightDefs = linear('sky', [[0, '#0d0a26'], [0.5, '#3a2a72'], [0.82, '#8a5fbf'], [1, '#e79ab6']])
    + linear('sea', [[0, '#8f5fa8'], [0.14, '#3c2b70'], [0.55, '#17113a'], [1, '#07051a']])
    + linear('foot', [[0, '#07051a', 0], [1, '#07051a', 0.94]])
    + radial('halo', [[0, '#ffe9d6', 0.75], [0.45, '#f3a9c4', 0.35], [1, '#8a5fbf', 0]])
    + radial('moon', [[0, '#fffaf0'], [0.75, '#ffe2cf'], [1, '#f7bfc4']], { fx: 0.38, fy: 0.35 })
    + blur('soft', 10);

function nightFerryShow() {
    const rand = rng('night-ferry');
    const horizon = 880;
    return canvas(1000, 1500, nightDefs,
        `<rect width="1000" height="${horizon}" fill="url(#sky)"/>
        ${stars(rand, 150, 1000, 620)}
        <circle cx="500" cy="560" r="480" fill="url(#halo)"/>
        <circle cx="500" cy="560" r="262" fill="url(#moon)"/>
        <g fill="#e9a9b4" opacity="0.32"><circle cx="410" cy="480" r="46"/><circle cx="592" cy="430" r="26"/><circle cx="620" cy="600" r="62"/><circle cx="470" cy="650" r="30"/></g>
        ${hills(rand, { width: 1000, base: horizon, height: 120, steps: 6, color: '#2b1f58' })}
        <rect y="${horizon}" width="1000" height="${1500 - horizon}" fill="url(#sea)"/>
        ${ripples(rand, 46, { cx: 500, spread: 520, top: horizon + 6, bottom: 1200, color: '#ffd9cf', opacity: 0.6 })}
        <g filter="url(#soft)">${smoke(rand, { x: 410, y: 640, count: 16, drift: 330, rise: 190, color: '#1a1238' })}</g>
        <g transform="translate(500 862) scale(1.08)">${ferry(rand, '#e0637c')}</g>
        <path d="M150 958 Q500 936 860 958 Q500 984 150 958 Z" fill="#07051a" opacity="0.6"/>
        <rect y="1000" width="1000" height="500" fill="url(#foot)"/>
        ${text('NIGHT FERRY', { x: 500, y: 1330, size: 138, font: 'Limelight', color: '#fff1ea' })}
        ${text('SOME CROSSINGS ONLY GO ONE WAY', { x: 500, y: 1400, size: 27, font: 'Inter Tight', color: '#f0a9bf', weight: 600, spacing: 8 })}`);
}

function nightFerrySeason() {
    const rand = rng('night-ferry-season-1');
    const horizon = 1010;
    const fog = Array.from({ length: 12 }, () =>
        `<ellipse cx="${round(between(rand, 0, 1000))}" cy="${round(between(rand, 900, 1090))}" rx="${round(between(rand, 180, 380))}" ry="${round(between(rand, 18, 46))}" fill="#e9b7cf" opacity="0.2"/>`).join('');
    return canvas(1000, 1500, nightDefs + linear('hull', [[0, '#120c2c'], [0.5, '#33255f'], [1, '#0d0922']], [0, 0, 1, 0]),
        `<rect width="1000" height="${horizon}" fill="url(#sky)"/>
        ${stars(rand, 120, 1000, 520)}
        <circle cx="500" cy="420" r="460" fill="url(#halo)"/>
        <circle cx="500" cy="330" r="150" fill="url(#moon)"/>
        <rect y="${horizon}" width="1000" height="${1500 - horizon}" fill="url(#sea)"/>
        <path d="M500 330 V470 M400 520 L500 350 L600 520" stroke="#120c2c" stroke-width="8" fill="none"/>
        <circle cx="500" cy="338" r="12" fill="#ff7a6b"/><circle cx="500" cy="338" r="44" fill="#ff7a6b" opacity="0.25"/>
        <path d="M366 590 L384 462 H616 L634 590 Z" fill="#1c153c"/>
        ${windows(rand, { x: 398, y: 490, columns: 6, rows: 1, dx: 35, dy: 0, w: 28, h: 46, lit: 1 })}
        <path d="M288 710 L308 584 H692 L712 710 Z" fill="#17112f"/>
        ${windows(rand, { x: 326, y: 616, columns: 9, rows: 1, dx: 39, dy: 0, w: 27, h: 40, lit: 0.8 })}
        <path d="M196 700 Q500 758 804 700 L752 930 Q690 1050 500 1090 Q310 1050 248 930 Z" fill="url(#hull)"/>
        <path d="M200 716 Q500 776 800 716 L795 740 Q500 800 205 740 Z" fill="#e0637c"/>
        <path d="M500 752 V1088" stroke="#0a0720" stroke-width="7"/>
        <circle cx="352" cy="830" r="15" fill="#0a0720"/><circle cx="648" cy="830" r="15" fill="#0a0720"/>
        <g filter="url(#soft)"><circle cx="262" cy="690" r="26" fill="#ff6b6b"/><circle cx="738" cy="690" r="26" fill="#6be0a5"/></g>
        ${ripples(rand, 34, { cx: 500, spread: 640, top: horizon + 60, bottom: 1180, color: '#ffd9cf', opacity: 0.45 })}
        <g filter="url(#soft)">${fog}</g>
        <rect y="1020" width="1000" height="480" fill="url(#foot)"/>
        ${text('NIGHT FERRY', { x: 500, y: 1302, size: 138, font: 'Limelight', color: '#fff1ea' })}
        ${text('SEASON 1', { x: 500, y: 1392, size: 52, font: 'Inter Tight', color: '#f0a9bf', weight: 700, spacing: 20 })}`);
}

function lastBoatOut() {
    const rand = rng('last-boat-out');
    const horizon = 610;
    const planks = Array.from({ length: 15 }, (_, index) => {
        const y = 760 + 320 * (index / 14) ** 1.5;
        return `<path d="M0 ${round(y)} H1920" stroke="#07051a" stroke-width="${round(2 + index * 0.6)}" opacity="0.7"/>`;
    }).join('');
    const posts = [90, 420, 1130, 1530, 1850].map(x => `<rect x="${x - 15}" y="652" width="30" height="128" rx="5" fill="#0a0720"/>`).join('');
    return canvas(1920, 1080, nightDefs
        + linear('pier', [[0, '#3a2a5c'], [1, '#110c28']])
        + linear('cone', [[0, '#ffdf9e', 0.6], [1, '#ffdf9e', 0.04]])
        + radial('pool', [[0, '#ffdf9e', 0.7], [1, '#ffdf9e', 0]]),
        `<rect width="1920" height="${horizon}" fill="url(#sky)"/>
        ${stars(rand, 160, 1920, 380)}
        <circle cx="1330" cy="330" r="430" fill="url(#halo)"/>
        <circle cx="1330" cy="330" r="128" fill="url(#moon)"/>
        ${hills(rand, { width: 1920, base: horizon, height: 130, steps: 9, color: '#2b1f58' })}
        <rect y="${horizon}" width="1920" height="${1080 - horizon}" fill="url(#sea)"/>
        ${ripples(rand, 30, { cx: 1330, spread: 520, top: horizon + 4, bottom: 770, color: '#ffd9cf', opacity: 0.6 })}
        <g filter="url(#soft)">${smoke(rand, { x: 1190, y: 430, count: 14, drift: 260, rise: 130, color: '#1a1238' })}</g>
        <g transform="translate(1262 594) scale(0.82)">${ferry(rand, '#e0637c')}</g>
        ${posts}
        <path d="M0 690 Q210 728 420 690 Q775 742 1130 690 Q1330 726 1530 690 Q1700 722 1920 690" stroke="#0a0720" stroke-width="8" fill="none"/>
        <rect y="756" width="1920" height="324" fill="url(#pier)"/>
        ${planks}
        <path d="M560 262 L330 900 H850 Z" fill="url(#cone)" filter="url(#soft)"/>
        <ellipse cx="590" cy="900" rx="330" ry="62" fill="url(#pool)"/>
        <path d="M470 900 V250 Q470 206 516 206 H560 V236" stroke="#0a0720" stroke-width="16" fill="none"/>
        <path d="M518 262 Q560 208 602 262 Z" fill="#0a0720"/><ellipse cx="560" cy="264" rx="34" ry="11" fill="#fff1c9"/>
        <g transform="translate(640 902)" fill="#0a0720">
            <ellipse cx="20" cy="2" rx="96" ry="13" opacity="0.55"/>
            <path d="M-26 0 L-22 -120 H24 L30 0 H8 L2 -92 L-6 0 Z"/>
            <path d="M-46 -84 L-36 -226 Q-30 -252 0 -254 Q32 -252 38 -226 L50 -84 Q2 -68 -46 -84 Z"/>
            <path d="M-12 -244 V-272 H16 V-244 Z"/><circle cx="2" cy="-280" r="26"/><path d="M-40 -292 Q2 -304 44 -292 L30 -298 L25 -330 Q2 -340 -21 -330 L-26 -298 Z"/>
            <path d="M34 -224 Q62 -170 62 -104 L46 -102 Q44 -160 24 -204 Z"/>
            <rect x="26" y="-86" width="76" height="60" rx="7"/><path d="M50 -86 V-100 H78 V-86" stroke="#0a0720" stroke-width="7" fill="none"/>
        </g>`);
}

export const EXAMPLES = [
    { id: 'harbor-lights', width: 1000, height: 1500, fonts: ['190px "Bebas Neue"'], draw: harborLights },
    { id: 'night-ferry', width: 1000, height: 1500, fonts: ['138px "Limelight"', '600 27px "Inter Tight"'], draw: nightFerryShow },
    { id: 'night-ferry-season-1', width: 1000, height: 1500, fonts: ['138px "Limelight"', '700 52px "Inter Tight"'], draw: nightFerrySeason },
    { id: 'night-ferry-last-boat-out', width: 1920, height: 1080, fonts: [], draw: lastBoatOut },
];
