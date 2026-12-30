import { holidayPictureUrl } from '../../../theme/holidayPictures';
import { useTemplateStyle } from '../../../theme/templateStyleContext';

/** A template's greeting on Home, with the picture its logo wears. Nothing without a message. */
export default function HolidayBanner({ className = '' }: { className?: string }) {
    const style = useTemplateStyle();
    const message = style?.banner?.message?.trim();
    if (!message) return null;
    const picture = holidayPictureUrl(style?.logo?.picture);
    return (
        <p
            className={`m-0 flex min-w-0 items-center justify-center gap-2 px-4 py-1.5 text-sm font-semibold ${className}`}
            style={{
                background: style?.banner?.fill ?? 'var(--vora-bg-raised)',
                color: style?.banner?.text ?? 'var(--vora-accent-text)',
                border: '1px solid var(--vora-accent-soft-hover)',
                borderRadius: 'var(--vora-radius-pill)',
            }}
        >
            {picture && <img src={picture} alt="" className="h-5 w-5 shrink-0" />}
            <span className="truncate">{message}</span>
        </p>
    );
}
