import VoraLogo from '../components/Client/Primitives/VoraLogo';
import { type ReactNode } from 'react';

interface AuthLayoutProps {
    title: string;
    subtitle: string;
    children: ReactNode;
}

export default function AuthLayout({ title, subtitle, children }: AuthLayoutProps) {
    return (
        <div
            data-vora-client=""
            data-vora-surface="login"
            className="relative min-h-screen flex flex-col items-center justify-center p-4 overflow-hidden"
            style={{ color: 'var(--vora-text-primary)' }}
        >
            <div
                aria-hidden="true"
                className="pointer-events-none absolute inset-0"
                style={{
                    background:
                        'radial-gradient(ellipse at top, color-mix(in srgb, var(--vora-accent-500) 14%, transparent) 0%, transparent 55%), radial-gradient(ellipse at bottom, color-mix(in srgb, var(--vora-accent-500) 8%, transparent) 0%, transparent 60%)',
                }}
            />

            <div
                className="relative max-w-md w-full p-8 rounded-2xl"
                style={{
                    background: 'color-mix(in srgb, var(--vora-bg-raised) 88%, transparent)',
                    border: '1px solid var(--vora-border-strong)',
                    boxShadow: 'var(--vora-shadow-overlay)',
                    backdropFilter: 'blur(12px)',
                    WebkitBackdropFilter: 'blur(12px)',
                }}
            >
                <div className="text-center mb-8 flex flex-col items-center">
                    <div className="flex items-center mb-3" role="img" aria-label="Vora">
                        <VoraLogo size={40} />
                        <span aria-hidden="true" className="text-4xl font-semibold" style={{ color: 'var(--vora-text-primary)', letterSpacing: '-0.02em' }}>ora</span>
                    </div>
                    {title === 'Vora'
                        ? <h1 className="sr-only">Vora</h1>
                        : <h1 className="text-2xl font-bold mb-2" style={{ color: 'var(--vora-text-primary)' }}>{title}</h1>}
                    <p className="text-sm" style={{ color: 'var(--vora-text-muted)' }}>{subtitle}</p>
                </div>
                {children}
            </div>
        </div>
    );
}
