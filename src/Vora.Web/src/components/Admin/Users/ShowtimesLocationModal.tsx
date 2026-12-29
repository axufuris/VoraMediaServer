import { useRef, useState } from 'react';
import { profileService, type UserProfileVM } from '../../../api/Users/profileService';
import { useDialog } from '../../../dialogs';
import { useModalEscape } from '../../../hooks/useModalEscape';
import { useFocusTrap } from '../../../hooks/useModalFocus';

interface ShowtimesLocationModalProps {
    profile: UserProfileVM;
    serverId?: string;
    onClose: () => void;
    onSaved: () => void | Promise<void>;
}

export default function ShowtimesLocationModal({ profile, serverId, onClose, onSaved }: ShowtimesLocationModalProps) {
    const dialog = useDialog();
    const [value, setValue] = useState(profile.showtimesLocation || '');
    const [saving, setSaving] = useState(false);
    const cardRef = useRef<HTMLDivElement>(null);
    useModalEscape(cardRef, true, onClose);
    useFocusTrap(cardRef, true);

    const handleSave = async () => {
        setSaving(true);
        try {
            const trimmed = value.trim();
            await profileService.adminSetShowtimesLocation(profile.id, trimmed === '' ? null : trimmed, serverId);
            await onSaved();
        } catch {
            await dialog.alert('Failed to save showtimes location.');
        } finally {
            setSaving(false);
        }
    };

    const handleClear = async () => {
        setSaving(true);
        try {
            await profileService.adminSetShowtimesLocation(profile.id, null, serverId);
            await onSaved();
        } catch {
            await dialog.alert('Failed to clear showtimes location.');
        } finally {
            setSaving(false);
        }
    };

    return (
        <div className="fixed inset-0 z-[200] flex items-center justify-center bg-[var(--vora-bg-overlay)] p-4">
            <div ref={cardRef} role="dialog" aria-modal="true" aria-label="Movie showtimes location" className="bg-[var(--vora-bg-canvas)] border border-[var(--vora-border-subtle)] rounded-[var(--vora-radius-md)] max-w-md w-full">
                <div className="p-5 border-b border-[var(--vora-border-subtle)]">
                    <h2 className="text-base font-semibold text-[var(--vora-text-primary)]">Movie showtimes location</h2>
                    <p className="text-xs text-[var(--vora-text-muted)] mt-1">
                        Set the ZIP code or city used to look up movie theaters for <span className="font-semibold text-[var(--vora-text-secondary)]">{profile.name}</span>. Leave blank to fall back to the server default.
                    </p>
                </div>
                <div className="p-5 space-y-3">
                    <input
                        type="text"
                        value={value}
                        onChange={e => setValue(e.target.value)}
                        placeholder="e.g. 90210, or Austin TX"
                        className="vora-input text-sm w-full"
                        maxLength={120}
                        autoFocus
                    />
                </div>
                <div className="p-5 border-t border-[var(--vora-border-subtle)] flex items-center justify-between gap-2">
                    <button
                        type="button"
                        onClick={handleClear}
                        disabled={saving || !profile.showtimesLocation}
                        className="text-xs font-semibold text-[var(--vora-text-muted)] hover:text-[var(--vora-danger-text)] cursor-pointer disabled:opacity-40 disabled:cursor-not-allowed"
                    >
                        Clear
                    </button>
                    <div className="flex gap-2">
                        <button type="button" onClick={onClose} disabled={saving} className="vora-button-secondary text-xs">Cancel</button>
                        <button type="button" onClick={handleSave} disabled={saving} className="vora-button-primary text-xs">
                            {saving ? 'Saving…' : 'Save'}
                        </button>
                    </div>
                </div>
            </div>
        </div>
    );
}
