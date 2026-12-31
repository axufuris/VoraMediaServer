import { useState } from 'react';
import { FieldLabel, Hint } from '../../../pages/Admin/SetupGuide/SetupParts';
import { copyText } from '../../../utils/copyText';
import Button from '../../Client/Primitives/Button';
import { TextField } from '../../Client/Primitives/Field';

interface AddressFieldProps {
    url: string;
    providerName: string;
}

export function AddressField({ url, providerName }: AddressFieldProps) {
    const [copied, setCopied] = useState(false);

    const copy = async () => {
        setCopied(await copyText(url));
    };

    return (
        <div>
            <FieldLabel htmlFor="webhook-address">Address to paste into {providerName}</FieldLabel>
            <div className="flex items-center gap-2 max-md:flex-wrap">
                <TextField
                    id="webhook-address"
                    type="text"
                    readOnly
                    value={url}
                    onFocus={e => e.currentTarget.select()}
                    className="min-w-0 flex-1 font-mono max-md:basis-full text-xs"
                />
                <Button type="button" onClick={copy} aria-label={copied ? 'Address copied' : 'Copy address'} size="xs" className="shrink-0">
                    {copied ? 'Copied' : 'Copy'}
                </Button>
            </div>
            <Hint>The app must be able to reach this address. Inside Docker that is usually the container name and port, not localhost.</Hint>
        </div>
    );
}

interface SecretFieldProps {
    secret: string | null;
    loadError?: string | null;
    initiallyRevealed?: boolean;
    regenerating?: boolean;
    onRegenerate?: () => Promise<boolean>;
}

export function SecretField({ secret, loadError = null, initiallyRevealed = false, regenerating = false, onRegenerate }: SecretFieldProps) {
    const [revealed, setRevealed] = useState(initiallyRevealed);
    const [copiedSecret, setCopiedSecret] = useState<string | null>(null);
    const copied = secret !== null && copiedSecret === secret;

    const copy = async () => {
        if (secret !== null && await copyText(secret)) setCopiedSecret(secret);
    };

    const regenerate = async () => {
        if (!onRegenerate) return;
        if (await onRegenerate()) setRevealed(true);
    };

    return (
        <div>
            <FieldLabel htmlFor="webhook-secret">Secret</FieldLabel>
            <div className="flex items-center gap-2 max-md:flex-wrap">
                <TextField
                    id="webhook-secret"
                    type={revealed ? 'text' : 'password'}
                    readOnly
                    autoComplete="off"
                    value={secret ?? ''}
                    placeholder={secret === null && !loadError ? 'Loading…' : ''}
                    onFocus={e => e.currentTarget.select()}
                    className="min-w-0 flex-1 font-mono max-md:basis-full text-xs"
                />
                <Button type="button" onClick={() => setRevealed(value => !value)} disabled={secret === null} aria-label={revealed ? 'Hide secret' : 'Reveal secret'} size="xs" className="shrink-0">
                    {revealed ? 'Hide' : 'Reveal'}
                </Button>
                <Button type="button" onClick={copy} disabled={secret === null} aria-label={copied ? 'Secret copied' : 'Copy secret'} size="xs" className="shrink-0">
                    {copied ? 'Copied' : 'Copy'}
                </Button>
                {onRegenerate && (
                    <Button type="button" onClick={regenerate} disabled={regenerating} aria-label="Regenerate secret" size="xs" className="shrink-0">
                        {regenerating ? 'Regenerating…' : 'Regenerate'}
                    </Button>
                )}
            </div>
            {loadError && <p role="alert" className="mt-1.5 text-xs text-[var(--vora-danger-text)]">{loadError}</p>}
        </div>
    );
}
