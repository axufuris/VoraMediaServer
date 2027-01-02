const BROWSERS: [RegExp, string][] = [
    [/Edg(e|A|iOS)?\//, 'Edge'],
    [/OPR\/|OPT\//, 'Opera'],
    [/SamsungBrowser\//, 'Samsung Internet'],
    [/Firefox\/|FxiOS\//, 'Firefox'],
    [/Chrome\/|CriOS\//, 'Chrome'],
    [/Safari\//, 'Safari'],
];

export function browserName(userAgent: string, system: string): string {
    const browser = BROWSERS.find(([mark]) => mark.test(userAgent))?.[1] ?? 'Web browser';
    const known = system.startsWith('Windows') ? 'Windows' : system;
    return known && known !== 'Unknown OS' ? `${browser} on ${known}` : browser;
}
