import { hasVoraPhoneApp, voraAppLink } from '../../utils/voraAppLink';
import { buttonClass } from '../Client/Primitives/controlClasses';

export function OpenInVoraAppButton({ serverUrl, code }: { serverUrl: string; code: string }) {
    if (!hasVoraPhoneApp()) return null;
    return (
        <a href={voraAppLink(serverUrl, code)} className={buttonClass('secondary', 'md', 'w-full no-underline')}>
            Open in the Vora app
        </a>
    );
}

export default function TvSignInNotice({ serverUrl, code }: { serverUrl: string; code: string | null }) {
    return (
        <div
            role="status"
            className="mb-6 space-y-3 rounded p-3 text-sm"
            style={{ color: 'var(--vora-text-primary)', background: 'color-mix(in srgb, var(--vora-accent-500) 12%, transparent)', border: '1px solid var(--vora-border-subtle)' }}
        >
            <p className="m-0">
                <span className="font-semibold">Signing in your TV.</span>{' '}
                Sign in here with your own account, then approve the TV. Your password stays on this page and goes to your server.
            </p>
            {code && <OpenInVoraAppButton serverUrl={serverUrl} code={code} />}
        </div>
    );
}
