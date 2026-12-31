import { useEffect, useState } from 'react';
import { Modal, ModalHeader } from '../../Common/Modal';
import type { AccessTemplateVM } from '../../../api/Users/accessTemplateService';
import { userService } from '../../../api/Users/userService';
import { externalSignInService, type SignInProviders } from '../../../api/Auth/externalSignInService';
import { resolveReason } from '../../../utils/apiError';
import { initialTemplateId } from './accessTemplates';
import TemplatePicker from './TemplatePicker';
import Button from '../../Client/Primitives/Button';
import { TextField } from '../../Client/Primitives/Field';
import ChoiceCard from '../Primitives/ChoiceCard';

// An admin adding someone directly, whatever the registration mode. The admin
// sets a starting password and passes it on; the person can change it from
// their account settings once they're in.
interface AddUserModalProps {
    serverId?: string;
    templates: AccessTemplateVM[];
    onClose: () => void;
    onCreated: () => void;
}

const MIN_PASSWORD_LENGTH = 8;

// Readable when read aloud or typed from a note: no 0/O or 1/l/I.
const PASSWORD_ALPHABET = 'abcdefghjkmnpqrstuvwxyzABCDEFGHJKLMNPQRSTUVWXYZ23456789';

function generatePassword(length = 12): string {
    const bytes = new Uint32Array(length);
    crypto.getRandomValues(bytes);
    return Array.from(bytes, b => PASSWORD_ALPHABET[b % PASSWORD_ALPHABET.length]).join('');
}

export default function AddUserModal({ serverId, templates, onClose, onCreated }: AddUserModalProps) {
    const [displayName, setDisplayName] = useState('');
    const [email, setEmail] = useState('');
    const [password, setPassword] = useState(() => generatePassword());
    const [saving, setSaving] = useState(false);
    const [error, setError] = useState<string | null>(null);
    const [created, setCreated] = useState<{ email: string; password: string | null } | null>(null);
    const [providers, setProviders] = useState<SignInProviders | null>(null);
    const [ssoChoice, setSsoChoice] = useState(false);
    const [templateId, setTemplateId] = useState(() => initialTemplateId(templates));

    useEffect(() => {
        let cancelled = false;
        externalSignInService.getProvidersFor(serverId)
            .then(result => { if (!cancelled) setProviders(result); })
            .catch(() => { if (!cancelled) setProviders(null); });
        return () => { cancelled = true; };
    }, [serverId]);

    const providerNames = providers?.providers.map(p => p.displayName) ?? [];
    const directory = providers?.directorySignInEnabled === true;
    const signInNames = directory ? [...providerNames, 'their directory account'] : providerNames;
    const hasProviders = signInNames.length > 0;
    const passwordAllowed = !hasProviders || providers?.passwordSignInEnabled !== false;
    const ssoOnly = hasProviders && (ssoChoice || !passwordAllowed);

    const canSave = displayName.trim() && email.includes('@') && (ssoOnly || password.length >= MIN_PASSWORD_LENGTH) && !saving;

    const handleSubmit = async (e: React.SyntheticEvent) => {
        e.preventDefault();
        if (!canSave) return;
        setSaving(true);
        setError(null);
        try {
            if (ssoOnly) {
                await userService.createSsoOnlyUser(email.trim(), displayName.trim(), templateId || null, serverId);
                setCreated({ email: email.trim().toLowerCase(), password: null });
            } else {
                await userService.createUser(email.trim(), displayName.trim(), password, templateId || null, serverId);
                setCreated({ email: email.trim().toLowerCase(), password });
            }
            onCreated();
        } catch (err) {
            setError(resolveReason(err) ?? 'Could not create the account.');
        } finally {
            setSaving(false);
        }
    };

    return (
        <Modal isOpen onClose={onClose} size="sm" zIndex="z-[200]" cardClassName="p-6">
            <ModalHeader title={created ? 'Account created' : 'Add user'} onClose={onClose} bordered={false} />

            {created ? (
                <div className="space-y-4">
                    <p className="text-sm text-[var(--vora-text-secondary)]">
                        {created.password === null
                            ? `Tell them to sign in with ${signInNames.join(' or ')} using this email. Their first sign-in links to this account.`
                            : 'Give these to them. They can change the password from their account settings after signing in.'}
                    </p>
                    <dl className="space-y-2 rounded-md border border-[var(--vora-border-subtle)] bg-[var(--vora-bg-sunken)] p-4 text-sm">
                        <div className="flex justify-between gap-4"><dt className="text-[var(--vora-text-muted)]">Email</dt><dd className="font-mono text-[var(--vora-text-primary)]">{created.email}</dd></div>
                        {created.password !== null && <div className="flex justify-between gap-4"><dt className="text-[var(--vora-text-muted)]">Password</dt><dd className="font-mono text-[var(--vora-text-primary)]">{created.password}</dd></div>}
                    </dl>
                    <div className="flex justify-end">
                        <Button type="button" onClick={onClose} variant="primary">Done</Button>
                    </div>
                </div>
            ) : (
                <form onSubmit={handleSubmit} className="space-y-4">
                    <div>
                        <label htmlFor="add-user-name" className="block text-xs font-bold uppercase tracking-widest text-[var(--vora-text-muted)] mb-1.5">Name</label>
                        <TextField id="add-user-name" autoFocus value={displayName} onChange={e => setDisplayName(e.target.value)} />
                    </div>
                    <div>
                        <label htmlFor="add-user-email" className="block text-xs font-bold uppercase tracking-widest text-[var(--vora-text-muted)] mb-1.5">Email</label>
                        <TextField id="add-user-email" type="email" value={email} onChange={e => setEmail(e.target.value)} />
                    </div>
                    {hasProviders && passwordAllowed && (
                        <div role="radiogroup" aria-label="How they sign in" className="grid gap-2 sm:grid-cols-2">
                            <ChoiceCard selected={!ssoOnly} onSelect={() => setSsoChoice(false)} title="With a password" description="You give them a starting password." />
                            <ChoiceCard selected={ssoOnly} onSelect={() => setSsoChoice(true)} title="Sign in with a provider" description="No password. Their first sign-in with this email links to the account." />
                        </div>
                    )}
                    {hasProviders && !passwordAllowed && (
                        <p className="text-xs text-[var(--vora-text-muted)]">Password sign-in is off, so this account signs in with {signInNames.join(' or ')}.</p>
                    )}
                    {!ssoOnly && (
                    <div>
                        <label htmlFor="add-user-password" className="block text-xs font-bold uppercase tracking-widest text-[var(--vora-text-muted)] mb-1.5">Starting password</label>
                        <div className="flex gap-2">
                            <TextField id="add-user-password" value={password} onChange={e => setPassword(e.target.value)} className="font-mono" />
                            <Button type="button" onClick={() => setPassword(generatePassword())} className="shrink-0">New</Button>
                        </div>
                        <p className="mt-1 text-xs text-[var(--vora-text-muted)]">At least {MIN_PASSWORD_LENGTH} characters. You'll see it again on the next screen.</p>
                    </div>
                    )}
                    <TemplatePicker id="add-user-template" templates={templates} value={templateId} onChange={setTemplateId} />
                    {error && <p role="alert" className="text-sm text-[var(--vora-danger-text)]">{error}</p>}
                    <div className="flex justify-end gap-2 pt-2">
                        <Button type="button" onClick={onClose}>Cancel</Button>
                        <Button type="submit" disabled={!canSave} variant="primary">
                            {saving ? 'Creating…' : 'Create account'}
                        </Button>
                    </div>
                </form>
            )}
        </Modal>
    );
}
