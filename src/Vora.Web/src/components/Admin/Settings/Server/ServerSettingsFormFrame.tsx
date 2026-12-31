import type { ReactNode } from 'react';
import Button from '../../../Client/Primitives/Button';
import type { ServerSettingsForm } from './useServerSettingsForm';
import { CARD_COLUMNS } from '../../Primitives/wideLayout';

interface ServerSettingsFormFrameProps {
    form: ServerSettingsForm;
    children: ReactNode;
}

export default function ServerSettingsFormFrame({ form, children }: ServerSettingsFormFrameProps) {
    return (
        <form onSubmit={e => { e.preventDefault(); void form.save(); }} className="space-y-6">
            <div className={CARD_COLUMNS}>{children}</div>
            <div className="flex flex-wrap items-center gap-3">
                <Button type="submit" disabled={form.isSaving || !form.isDirty} variant="primary">
                    {form.isSaving ? 'Saving…' : 'Save changes'}
                </Button>
                {form.isDirty && <p role="status" className="text-sm text-[var(--vora-text-secondary)]">You have unsaved changes.</p>}
            </div>
        </form>
    );
}
