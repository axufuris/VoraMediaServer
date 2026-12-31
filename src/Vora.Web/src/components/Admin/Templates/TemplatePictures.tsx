import { useId, useState, type ReactNode } from 'react';
import { buttonClass } from '../../Client/Primitives/controlClasses';
import type { PartialThemeManifest, BackgroundSlot, ThemeBackgrounds, ThemeManifest } from '../../../theme/types';
import { formatColor, parseColor } from '../../../theme/templateColors';
import InfoTip from '../Primitives/InfoTip';
import { ColorInput } from './TemplateFieldControl';
import { CROP_SCREENS, POSITION_LABELS, positionsThatMatter, visiblePart } from './pictureCrop';
import { sanitizeImageUrl } from '../../../theme/applyTheme';
import { safeImageUrl } from '../../../utils/safeUrl';
import Button from '../../Client/Primitives/Button';
import { SelectField } from '../../Client/Primitives/Field';

export interface PictureSlotInfo<TSlot extends keyof ThemeBackgrounds> {
    key: TSlot;
    label: string;
    hint: string;
    /** A strip across the page rather than the whole of it, so a screen's shape says nothing about its crop. */
    isStrip?: boolean;
}

interface TemplatePicturesProps<TSlot extends keyof ThemeBackgrounds> {
    slots: readonly PictureSlotInfo<TSlot>[];
    intro: string;
    /** What the wide frame over a picture stands for. */
    wideScreen: string;
    draft: PartialThemeManifest;
    complete: ThemeManifest;
    /** Stores the file with the template and gives back its name. */
    onUpload: (file: File) => Promise<string | null>;
    onChange: (slot: TSlot, value: BackgroundSlot | undefined) => void;
}

const SIZES = [
    { value: 'cover', label: 'Fill the screen' },
    { value: 'contain', label: 'Show the whole picture' },
];

function CropPreview({ src, wideScreen, aspect, position, onLoad }: { src: string; wideScreen: string; aspect: number | null; position: string; onLoad: (aspect: number) => void }) {
    return (
        <figure className="m-0 flex flex-wrap items-center gap-4">
            <div className="relative shrink-0 overflow-hidden rounded">
                <img
                    src={src}
                    alt=""
                    className="block max-h-40 max-w-56"
                    onLoad={e => {
                        const { naturalWidth, naturalHeight } = e.currentTarget;
                        if (naturalWidth && naturalHeight) onLoad(naturalWidth / naturalHeight);
                    }}
                />
                {aspect && CROP_SCREENS.map((screen, index) => {
                    const part = visiblePart(aspect, screen.aspect, position);
                    return (
                        <span
                            key={screen.label}
                            data-testid={`crop-${screen.label}`}
                            className="absolute border-2"
                            style={{
                                left: `${part.left}%`,
                                top: `${part.top}%`,
                                width: `${part.width}%`,
                                height: `${part.height}%`,
                                borderStyle: index === 0 ? 'solid' : 'dashed',
                                borderColor: 'var(--vora-accent-500)',
                            }}
                        />
                    );
                })}
            </div>
            <figcaption className="min-w-0 flex-1 basis-40 text-xs" style={{ color: 'var(--vora-text-muted)' }}>
                The solid frame is what a {wideScreen} shows. The dashed frame is what a phone held upright shows.
            </figcaption>
        </figure>
    );
}

function Picture({ slot, wideScreen, picture, complete, onUpload, onChange }: {
    slot: PictureSlotInfo<keyof ThemeBackgrounds>;
    wideScreen: string;
    picture: BackgroundSlot | null | undefined;
    complete: ThemeManifest;
    onUpload: (file: File) => Promise<string | null>;
    onChange: (value: BackgroundSlot | undefined) => void;
}) {
    const id = useId();
    const [isUploading, setIsUploading] = useState(false);
    const [shape, setShape] = useState<{ src: string; aspect: number } | null>(null);
    const src = picture?.image ? safeImageUrl(sanitizeImageUrl(picture.image, complete.assetsBaseUrl)) : undefined;
    const aspect = shape?.src === src ? shape?.aspect ?? null : null;
    const position = picture?.position ?? 'center';
    const isWhole = picture?.size === 'contain';
    const canvas = parseColor(complete.tokens.colors.bgCanvas) ?? { r: 0, g: 0, b: 0, a: 1 };

    const upload = async (file: File) => {
        setIsUploading(true);
        const image = await onUpload(file);
        setIsUploading(false);
        if (image) onChange({ size: 'cover', position: 'center', tint: formatColor({ ...canvas, a: 0.6 }), ...picture, image });
    };

    const offered = aspect && !slot.isStrip ? positionsThatMatter(aspect, isWhole) : Object.keys(POSITION_LABELS);
    const positions = (offered.includes(position) ? offered : [...offered, position]).map(value => ({ value, label: POSITION_LABELS[value] ?? value }));

    const select = (name: string, label: string, hint: string, info: ReactNode, value: string, options: typeof SIZES, pick: (value: string) => void) => (
        <div className="flex items-center justify-between gap-3 text-sm" style={{ color: 'var(--vora-text-primary)' }}>
            <div className="min-w-0">
                <div className="flex items-center gap-1.5">
                    <label htmlFor={`${id}-${name}`}>{label}</label>
                    <InfoTip label={label}>{info}</InfoTip>
                </div>
                <span className="block text-xs" style={{ color: 'var(--vora-text-muted)' }}>{hint}</span>
            </div>
            <SelectField id={`${id}-${name}`} value={value} onChange={e => pick(e.target.value)} className="shrink-0" style={{ width: '14rem' }}>
                {options.map(option => <option key={option.value} value={option.value}>{option.label}</option>)}
            </SelectField>
        </div>
    );

    return (
        <section className="border-t py-4 first:border-t-0" style={{ borderColor: 'var(--vora-border-subtle)' }}>
            <div className="flex flex-wrap items-center justify-between gap-3">
                <div className="min-w-0">
                    <h3 className="m-0 text-sm font-semibold" style={{ color: 'var(--vora-text-primary)' }}>{slot.label}</h3>
                    <p className="m-0 text-xs" style={{ color: 'var(--vora-text-muted)' }}>{slot.hint}</p>
                </div>
                <div className="flex gap-2">
                    <label htmlFor={`${id}-file`} className={buttonClass('secondary', 'xs', 'focus-within:outline-2')} aria-disabled={isUploading}>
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
                        <Button type="button" onClick={() => onChange(undefined)} variant="danger-soft" size="xs">
                            Remove
                        </Button>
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
                    {select(
                        'size',
                        'Size',
                        'How it fits a screen of another shape.',
                        'Fill the screen makes the picture cover everything and cuts off what does not fit. Show the whole picture cuts nothing off, and leaves the background color showing at the edges.',
                        picture.size ?? 'cover',
                        SIZES,
                        size => onChange({ ...picture, size }),
                    )}
                    {select(
                        'position',
                        isWhole ? 'Where it sits' : 'Part to keep in view',
                        isWhole ? 'On a screen with room left over.' : 'On a screen that cuts some of it off.',
                        isWhole
                            ? 'Which side of the screen the picture is placed against. You only see a difference on a screen of another shape than the picture.'
                            : 'A screen of another shape than the picture shows only part of it. This picks which part. On a wide picture you see it mostly on a phone held upright, and a TV or computer may look the same whatever you choose.',
                        position,
                        positions,
                        value => onChange({ ...picture, position: value }),
                    )}
                    {src && !isWhole && !slot.isStrip && <CropPreview src={src} wideScreen={wideScreen} aspect={aspect} position={position} onLoad={value => setShape({ src, aspect: value })} />}
                </div>
            )}
        </section>
    );
}

export default function TemplatePictures<TSlot extends keyof ThemeBackgrounds>({ slots, intro, wideScreen, draft, complete, onUpload, onChange }: TemplatePicturesProps<TSlot>) {
    return (
        <div>
            <p className="m-0 mb-3 text-sm" style={{ color: 'var(--vora-text-muted)' }}>
                {intro} JPEG, PNG or WebP, up to 10 MB.
            </p>
            <p className="m-0 mb-3 text-sm" style={{ color: 'var(--vora-text-muted)' }}>
                <strong style={{ color: 'var(--vora-text-primary)' }}>Best size: 2560 × 1440</strong> (width × height), a wide 16:9 picture. Anything larger is scaled down.
                A picture that fills the screen shows about a quarter of its width on a phone held upright, so keep what matters in the part you keep in view.
            </p>
            {slots.map(slot => (
                <Picture
                    key={slot.key}
                    slot={slot}
                    wideScreen={wideScreen}
                    picture={draft.backgrounds?.[slot.key]}
                    complete={complete}
                    onUpload={onUpload}
                    onChange={value => onChange(slot.key, value)}
                />
            ))}
        </div>
    );
}
