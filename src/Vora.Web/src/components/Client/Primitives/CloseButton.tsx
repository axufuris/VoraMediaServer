import IconButton, { type IconButtonProps } from './IconButton';

export default function CloseButton({ className, ...rest }: Omit<IconButtonProps, 'children' | 'shape' | 'surface'>) {
    return (
        <IconButton aria-label="Close" {...rest} className={`h-8 w-8 shrink-0 text-[var(--vora-text-muted)] ${className ?? ''}`.trim()}>
            <svg aria-hidden="true" width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2.5" strokeLinecap="round">
                <path d="M6 6l12 12M18 6L6 18" />
            </svg>
        </IconButton>
    );
}
