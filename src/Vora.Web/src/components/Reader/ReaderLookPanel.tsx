import type { CSSProperties, ReactNode } from 'react';
import { FONT_FAMILIES } from '../../reader/readerFonts';
import { READER_THEMES } from '../../reader/readerThemes';
import type { ReaderFont } from '../../reader/readingTypes';
import Button from '../Client/Primitives/Button';
import Chip from '../Client/Primitives/Chip';
import Switch from '../Client/Primitives/Switch';
import { DEFAULT_PREFERENCES, TEXT_SCALES, type ReaderPreferences, type ReaderThemeChoice } from './readerPreferences';
import ReaderPanel from './ReaderPanel';

interface ReaderLookPanelProps {
    preferences: ReaderPreferences;
    onChange: (change: Partial<ReaderPreferences>) => void;
    fixed: boolean;
    onClose: () => void;
    children?: ReactNode;
}

interface Choice<T> {
    value: T;
    label: string;
}

const THEMES: Choice<ReaderThemeChoice>[] = [
    { value: 'light', label: 'Light' }, { value: 'sepia', label: 'Sepia' }, { value: 'dark', label: 'Dark' },
    { value: 'black', label: 'Black' }, { value: 'contrast', label: 'High contrast' }, { value: 'app', label: 'Match Vora' },
];
const FONTS: Choice<ReaderFont>[] = [
    { value: 'literata', label: 'Literata' }, { value: 'publisher', label: "Book's own" },
    { value: 'sans', label: 'Sans' }, { value: 'opendyslexic', label: 'OpenDyslexic' },
];
const LINES: Choice<number | null>[] = [
    { value: null, label: "Book's own" }, { value: 1.3, label: 'Tight' }, { value: 1.6, label: 'Normal' }, { value: 2, label: 'Loose' },
];
const MARGINS: Choice<ReaderPreferences['margins']>[] = [
    { value: 'narrow', label: 'Narrow' }, { value: 'normal', label: 'Normal' }, { value: 'wide', label: 'Wide' },
];
const LAYOUTS: Choice<ReaderPreferences['layout']>[] = [{ value: 'pages', label: 'Pages' }, { value: 'scroll', label: 'Scroll' }];
const ALIGNMENTS: Choice<boolean | null>[] = [
    { value: null, label: "Book's own" }, { value: false, label: 'Left' }, { value: true, label: 'Justified' },
];

function Setting({ label, children }: { label: string; children: ReactNode }) {
    return (
        <div role="group" aria-label={label} className="flex flex-col gap-2">
            <span className="text-sm text-[var(--vora-text-secondary)]">{label}</span>
            <div className="flex flex-wrap gap-2">{children}</div>
        </div>
    );
}

function Choices<T extends string | number | boolean | null>({ label, options, value, onPick, styleOf }: {
    label: string;
    options: Choice<T>[];
    value: T;
    onPick: (value: T) => void;
    styleOf?: (value: T) => CSSProperties;
}) {
    return (
        <Setting label={label}>
            {options.map(option => (
                <Chip key={String(option.value)} type="button" size="sm" selected={option.value === value} aria-pressed={option.value === value} style={styleOf?.(option.value)} onClick={() => onPick(option.value)}>
                    {option.label}
                </Chip>
            ))}
        </Setting>
    );
}

function Toggle({ label, checked, onChange }: { label: string; checked: boolean; onChange: (checked: boolean) => void }) {
    return (
        <div className="flex items-center justify-between gap-4 text-sm">
            <span>{label}</span>
            <Switch aria-label={label} checked={checked} onChange={onChange} />
        </div>
    );
}

function ThemeSwatch({ theme }: { theme: ReaderThemeChoice }) {
    const style: CSSProperties = theme === 'app'
        ? { background: 'var(--vora-bg-canvas)', color: 'var(--vora-text-primary)' }
        : { background: READER_THEMES[theme].background, color: READER_THEMES[theme].text };
    return <span aria-hidden="true" style={style} className="mr-2 inline-flex h-5 w-5 items-center justify-center rounded-[var(--vora-shape-pill)] border border-[var(--vora-border-strong)] text-[0.625rem] font-bold">A</span>;
}

export default function ReaderLookPanel({ preferences, onChange, fixed, onClose, children }: ReaderLookPanelProps) {
    const size = TEXT_SCALES.indexOf(preferences.textScale);
    return (
        <ReaderPanel title="Text and pages" onClose={onClose}>
            <div className="flex flex-col gap-5 overflow-y-auto px-5 pb-5 pt-2">
                {children}
                <Setting label="Theme">
                    {THEMES.map(({ value, label }) => (
                        <Chip key={value} type="button" size="sm" selected={preferences.theme === value} aria-pressed={preferences.theme === value} onClick={() => onChange({ theme: value })}>
                            <ThemeSwatch theme={value} />{label}
                        </Chip>
                    ))}
                </Setting>
                {fixed ? <p className="text-sm text-[var(--vora-text-muted)]">This book has fixed pages, so its text can't be changed.</p> : (
                    <>
                        <Setting label="Text size">
                            <div className="flex w-full items-center gap-3">
                                <Button type="button" size="sm" aria-label="Smaller text" disabled={size <= 0} onClick={() => onChange({ textScale: TEXT_SCALES[size - 1] })}><span className="text-xs">A</span></Button>
                                <output className="min-w-14 text-center text-sm tabular-nums">{Math.round(preferences.textScale * 100)}%</output>
                                <Button type="button" size="sm" aria-label="Larger text" disabled={size >= TEXT_SCALES.length - 1} onClick={() => onChange({ textScale: TEXT_SCALES[size + 1] })}><span className="text-lg leading-none">A</span></Button>
                            </div>
                        </Setting>
                        <Choices label="Font" options={FONTS} value={preferences.font} onPick={font => onChange({ font })} styleOf={font => ({ fontFamily: FONT_FAMILIES[font] ?? undefined })} />
                        <Toggle label="Bold text" checked={preferences.bold} onChange={bold => onChange({ bold })} />
                        <Choices label="Layout" options={LAYOUTS} value={preferences.layout} onPick={layout => onChange({ layout })} />
                        {preferences.layout === 'pages' && <Toggle label="Two pages when there is room" checked={preferences.spreads} onChange={spreads => onChange({ spreads })} />}
                        <Choices label="Margins" options={MARGINS} value={preferences.margins} onPick={margins => onChange({ margins })} />
                        <Choices label="Line spacing" options={LINES} value={preferences.lineHeight} onPick={lineHeight => onChange({ lineHeight })} />
                        <Toggle label="Wider word spacing" checked={preferences.wordSpacing !== null} onChange={wide => onChange({ wordSpacing: wide ? 0.25 : null })} />
                        <Choices label="Alignment" options={ALIGNMENTS} value={preferences.justify} onPick={justify => onChange({ justify })} />
                        <Toggle label="Hyphenate long words" checked={preferences.hyphens === true} onChange={hyphens => onChange({ hyphens: hyphens || null })} />
                        <Button type="button" variant="secondary" size="sm" onClick={() => onChange(DEFAULT_PREFERENCES)}>Reset to defaults</Button>
                    </>
                )}
            </div>
        </ReaderPanel>
    );
}
