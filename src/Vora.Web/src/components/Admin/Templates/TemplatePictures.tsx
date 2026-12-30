import { useId, useState } from 'react';
import type { PartialThemeManifest, BackgroundSlot, ThemeManifest } from '../../../theme/types';
import { formatColor, parseColor } from '../../../theme/templateColors';
import { ColorInput } from './TemplateFieldControl';
import { PICTURE_SLOTS, type PictureSlot } from './templateFields';

interface TemplatePicturesProps {
    draft: PartialThemeManifest;
    complete: ThemeManifest;
    /** Stores the file with the template and gives back its name. */
    onUpload: (file: File) => Promise<string | null>;
    onChange: (slot: PictureSlot, value: BackgroundSlot | undefined) => void;
}

const POSITIONS = [
    { value: 'center', label: 'Middle' },
    { value: 'top', label: 'Top' },
    { value: 'bottom', label: 'Bottom' },
    { value: 'left', label: 'Left' },
    { value: 'right', label: 'Right' },
];

const SIZES = [
    { value: 'cover', label: 'Fill the screen' },
    { value: 'contain', label: 'Show the whole picture' },
];

function Picture({ slot, picture, complete, onUpload, onChange }: {
    slot: typeof PICTURE_SLOTS[number];
    picture: BackgroundSlot | null | undefined;
    complete: ThemeManifest;
    onUpload: TemplatePicturesProps['onUpload'];
    onChange: (value: BackgroundSlot | undefined) => void;
}) {
    const id = useId();
    const [isUploading, setIsUploading] = useState(false);
    const canvas = parseColor(complete.tokens.colors.bgCanvas) ?? { r: 0, g: 0, b: 0, a: 1 };

    const upload = async (file: File) => {
        setIsUploading(true);
        const image = await onUpload(file);
        setIsUploading(false);
        if (image) onChange({ size: 'cover', position: 'center', tint: formatColor({ ...canvas, a: 0.6 }), ...picture, image });
    };

    const select = (label: string, value: string, options: typeof SIZES, pick: (value: string) => void) => (
        <label className="flex items-center justify-between gap-3 text-sm" style={{ color: 'var(--vora-text-primary)' }}>
            {label}
            <select value={value} onChange={e => pick(e.target.value)} className="vora-input cursor-pointer" style={{ width: '14rem' }}>
                {options.map(option => <option key={option.value} value={option.value}>{option.label}</option>)}
                {!options.some(option => option.value === value) && <option value={value}>{value}</option>}
            </select>
        </label>
    );

    return (
        <section className="border-t py-4 first:border-t-0" style={{ borderColor: 'var(--vora-border-subtle)' }}>
            <div className="flex flex-wrap items-center justify-between gap-3">
                <div className="min-w-0">
                    <h3 className="m-0 text-sm font-semibold" style={{ color: 'var(--vora-text-primary)' }}>{slot.label}</h3>
                    <p className="m-0 text-xs" style={{ color: 'var(--vora-text-muted)' }}>{slot.hint}</p>
                </div>
                <div className="flex gap-2">
                    <label htmlFor={`${id}-file`} className="vora-button-secondary text-xs focus-within:outline-2" aria-disabled={isUploading}>
                        {isUploading ? 'Uploading…' : picture ? 'Change picture' : 'Add picture'}
                        <input
                            id={`${id}-file`}
                            type="file"
                            accept="image/jpeg,image/png,image/webp"
                            disabled={isUploading}
                            aria-label={`Picture for ${slot.label}`}
                            className="sr-only"
                            onChange={e => {
                                const file = e.target.files?.[0];
                                e.target.value = '';
                                if (file) void upload(file);
                            }}
                        />
                    </label>
                    {picture && (
                        <button type="button" onClick={() => onChange(undefined)} className="vora-button-secondary text-xs" style={{ color: 'var(--vora-danger-text)' }}>
                            Remove
                        </button>
                    )}
                </div>
            </div>

            {picture && (
                <div className="mt-4 space-y-3">
                    <div className="flex flex-wrap items-center justify-between gap-3">
                        <label htmlFor={`${id}-tint`} className="text-sm" style={{ color: 'var(--vora-text-primary)' }}>
                            Color over the picture
                            <span className="block text-xs" style={{ color: 'var(--vora-text-muted)' }}>More of it makes text easier to read.</span>
                        </label>
                        <div className="flex items-center gap-2">
                            <ColorInput
                                id={`${id}-tint`}
                                label="Color over the picture"
                                value={picture.tint ?? formatColor({ ...canvas, a: 0 })}
                                onChange={tint => onChange({ ...picture, tint })}
                            />
                        </div>
                    </div>
                    {select('Size', picture.size ?? 'cover', SIZES, size => onChange({ ...picture, size }))}
                    {select('Part to keep in view', picture.position ?? 'center', POSITIONS, position => onChange({ ...picture, position }))}
                </div>
            )}
        </section>
    );
}

export default function TemplatePictures({ draft, complete, onUpload, onChange }: TemplatePicturesProps) {
    return (
        <div>
            <p className="m-0 mb-3 text-sm" style={{ color: 'var(--vora-text-muted)' }}>
                Each one is shown behind the page on every device, never while something plays. JPEG, PNG or WebP, up to 10 MB.
            </p>
            {PICTURE_SLOTS.map(slot => (
                <Picture
                    key={slot.key}
                    slot={slot}
                    picture={draft.backgrounds?.[slot.key]}
                    complete={complete}
                    onUpload={onUpload}
                    onChange={value => onChange(slot.key, value)}
                />
            ))}
        </div>
    );
}
