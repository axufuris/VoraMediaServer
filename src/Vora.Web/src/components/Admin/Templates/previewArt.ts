const poster = (from: string, to: string) => 'data:image/svg+xml,' + encodeURIComponent(
    `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 200 300" preserveAspectRatio="xMidYMid slice"><defs><linearGradient id="g" x1="0" y1="0" x2="1" y2="1"><stop stop-color="${from}"/><stop offset="1" stop-color="${to}"/></linearGradient></defs><rect width="200" height="300" fill="url(#g)"/><circle cx="142" cy="92" r="46" fill="#fff" opacity=".18"/><path d="M0 232 64 170l44 40 38-30 54 52v68H0z" fill="#000" opacity=".3"/></svg>`);

export const PREVIEW_TITLES = [
    { title: 'Harbor Lights', year: '2024', imageUrl: poster('#1d4e89', '#7bb0d6') },
    { title: 'The Long Orchard', year: '2019', imageUrl: poster('#5a7d2b', '#d8c24a') },
    { title: 'Copper Sky', year: '2022', imageUrl: poster('#a63c1d', '#f0a44b') },
    { title: 'Night Ferry', year: '2021', imageUrl: poster('#2c2250', '#8a5fbf') },
    { title: 'Paper Mountains', year: '2023', imageUrl: poster('#0f5e59', '#79c7b0') },
    { title: 'Second Winter', year: '2018', imageUrl: poster('#4c5a6a', '#c9d3dc') },
    { title: 'Red Lantern Road', year: '2020', imageUrl: poster('#7a1430', '#e0637c') },
    { title: 'Low Tide', year: '2017', imageUrl: poster('#205072', '#56c596') },
    { title: 'A Quiet Engine', year: '2025', imageUrl: poster('#3b3b3b', '#a8a29a') },
    { title: 'Marigold', year: '2016', imageUrl: poster('#b3541e', '#ffd166') },
    { title: 'North of Here', year: '2015', imageUrl: poster('#26436b', '#a7c4e5') },
    { title: 'The Glass Fair', year: '2024', imageUrl: poster('#6b2d5c', '#f0a6ca') },
];

export const PREVIEW_EPISODES = [
    { title: 'Last Boat Out', overview: 'A stranger pays for two tickets and boards alone.', imageUrl: poster('#2c2250', '#c06a8f') },
    { title: 'Fog Signal', overview: 'The horn sounds from a pier that closed years ago.', imageUrl: poster('#1f3a4d', '#8fb7c9') },
    { title: 'The Manifest', overview: 'One name is on every list, and nobody remembers the face.', imageUrl: poster('#4a2a1a', '#e0a25c') },
    { title: 'Slack Water', overview: 'With the engine out, the crew has until the tide turns.', imageUrl: poster('#14403c', '#6fc2a5') },
    { title: 'Far Shore', overview: 'The captain finally steps off.', imageUrl: poster('#3a1838', '#f0b07a') },
];
