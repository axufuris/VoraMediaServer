import { useId } from 'react';
import { holidayPictureUrl, logoPicturePlace } from '../../../theme/holidayPictures';
import { useTemplateStyle } from '../../../theme/templateStyleContext';

const BOX = 64;

/** The V that starts the wordmark, in the template's logo color and with its holiday picture. */
export default function VoraLogo({ size }: { size: number }) {
    const gradient = useId();
    const logo = useTemplateStyle()?.logo;
    const picture = holidayPictureUrl(logo?.picture);
    const place = logoPicturePlace(logo?.picture);
    const share = (units: number) => `${(units / BOX) * 100}%`;
    return (
        <span aria-hidden="true" className="relative inline-block shrink-0" style={{ width: size, height: size }}>
            <svg width={size} height={size} viewBox={`0 0 ${BOX} ${BOX}`} className="block">
                <defs>
                    <linearGradient id={gradient} x1="0.1" y1="0" x2="0.55" y2="1">
                        <stop offset="0" stopColor={logo?.color ?? 'var(--vora-accent-text)'} />
                        <stop offset="1" stopColor={logo?.color ?? 'var(--vora-accent-500)'} />
                    </linearGradient>
                </defs>
                <path d="M6 8 L18 8 L32 40 L46 8 L58 8 L32 60 Z" fill={`url(#${gradient})`} />
            </svg>
            {picture && (
                <img
                    src={picture}
                    alt=""
                    className="pointer-events-none absolute max-w-none"
                    style={{ width: share(place.size), height: share(place.size), left: share(place.x - place.size / 2), top: share(place.y - place.size / 2) }}
                />
            )}
        </span>
    );
}
