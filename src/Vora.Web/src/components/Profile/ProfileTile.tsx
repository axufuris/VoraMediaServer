interface ProfileTileProps {
    name: string;
    imageUrl?: string | null;
    hasPin: boolean;
    onClick: () => void;
}

export default function ProfileTile({ name, imageUrl, hasPin, onClick }: ProfileTileProps) {
    return (
        <div onClick={onClick} className="flex flex-col items-center group cursor-pointer w-32">
            <div
                className="w-32 h-32 rounded-xl overflow-hidden transition-all relative"
                style={{
                    background: 'var(--vora-bg-surface)',
                    border: '3px solid transparent',
                    boxShadow: 'var(--vora-shadow-overlay)',
                }}
                onMouseEnter={e => {
                    e.currentTarget.style.borderColor = 'var(--vora-accent-500)';
                    e.currentTarget.style.transform = 'translateY(-3px)';
                }}
                onMouseLeave={e => {
                    e.currentTarget.style.borderColor = 'transparent';
                    e.currentTarget.style.transform = 'translateY(0)';
                }}
            >
                {imageUrl ? (
                    <img src={imageUrl} alt={name} className="w-full h-full object-cover" />
                ) : (
                    <div
                        className="w-full h-full flex items-center justify-center text-4xl font-bold"
                        style={{ color: 'var(--vora-text-muted)', background: 'var(--vora-bg-surface)' }}
                    >
                        {name.charAt(0).toUpperCase()}
                    </div>
                )}
                {hasPin && (
                    <div
                        className="absolute bottom-2 right-2 p-1.5 rounded-full"
                        style={{ background: 'color-mix(in srgb, var(--vora-bg-canvas) 75%, transparent)', border: '1px solid var(--vora-border-subtle)' }}
                    >
                        <svg className="w-4 h-4" fill="currentColor" viewBox="0 0 20 20" style={{ color: 'var(--vora-text-secondary)' }}>
                            <path fillRule="evenodd" d="M5 9V7a5 5 0 0110 0v2a2 2 0 012 2v5a2 2 0 01-2 2H5a2 2 0 01-2-2v-5a2 2 0 012-2zm8-2v2H7V7a3 3 0 016 0z" clipRule="evenodd" />
                        </svg>
                    </div>
                )}
            </div>
            <span
                className="mt-4 font-medium text-lg transition-colors group-hover:text-[var(--vora-text-primary)]"
                style={{ color: 'var(--vora-text-muted)' }}
            >
                {name}
            </span>
        </div>
    );
}
