import { useEffect, useId, useState } from 'react';
import { voiceService, type VoiceChoices, type VoiceChoicesView, type VoiceOwner, type VoraVoice } from '../../api/Voices/voiceService';
import { useDialog } from '../../dialogs';
import { errorDetail } from '../../utils/apiError';
import { SelectField } from '../Client/Primitives/Field';
import { voiceLabel } from './voiceLabel';

interface VoiceChoicesCardProps {
    owner: VoiceOwner;
    description: string;
    serverId?: string;
}

interface VoiceSelectProps {
    label: string;
    voices: VoraVoice[];
    chosen?: string | null;
    otherwise?: string | null;
    isDefault: boolean;
    disabled: boolean;
    onPick: (voice: string | null) => void;
}

function VoiceSelect({ label, voices, chosen, otherwise, isDefault, disabled, onPick }: VoiceSelectProps) {
    const id = useId();
    const fallback = voices.find(voice => voice.id === otherwise)?.name;
    const known = voices.some(voice => voice.id === chosen) ? chosen : null;
    return (
        <div>
            <label htmlFor={id} className="mb-1.5 block text-xs font-semibold uppercase tracking-wider text-[var(--vora-text-muted)]">{label}</label>
            <SelectField id={id} className="w-full" value={known ?? ''} disabled={disabled} onChange={event => onPick(event.target.value || null)}>
                <option value="">{isDefault ? "Vora's choice" : 'Server default'}{fallback && ` (${fallback})`}</option>
                {voices.map(voice => <option key={voice.id} value={voice.id}>{voiceLabel(voice)}</option>)}
            </SelectField>
        </div>
    );
}

export default function VoiceChoicesCard({ owner, description, serverId }: VoiceChoicesCardProps) {
    const dialog = useDialog();
    const [voices, setVoices] = useState<VoraVoice[]>([]);
    const [view, setView] = useState<VoiceChoicesView | null>(null);
    const [saving, setSaving] = useState(false);

    useEffect(() => {
        let live = true;
        const load = async () => {
            const list = await voiceService.list(serverId);
            if (!list.areReady || !list.inUse) return;
            const choices = await voiceService.getChoices(owner, serverId);
            if (!live) return;
            setVoices(list.voices);
            setView(choices);
        };
        load().catch(error => console.warn('Failed to load the voices', error));
        return () => { live = false; };
    }, [owner, serverId]);

    if (!view) return null;

    const save = async (change: VoiceChoices) => {
        setSaving(true);
        try {
            setView(await voiceService.saveChoices(owner, { ...view.chosen, ...change }, serverId));
        } catch (error) {
            await dialog.alert({ title: "Couldn't save the voice", message: errorDetail(error, 'Try again in a moment.'), tone: 'danger' });
        } finally {
            setSaving(false);
        }
    };

    const shared = { voices, isDefault: owner === 'defaults', disabled: saving };
    return (
        <section className="vora-card p-6" aria-label="Voices for reading aloud">
            <h2 className="m-0 mb-1 text-base font-semibold text-[var(--vora-text-primary)]">Voices for reading aloud</h2>
            <p className="m-0 mb-5 text-sm text-[var(--vora-text-muted)]">{description}</p>
            <div className="grid grid-cols-1 gap-5 md:grid-cols-2">
                <VoiceSelect {...shared} label="Ebooks" chosen={view.chosen.ebook} otherwise={view.otherwise.ebook} onPick={ebook => { void save({ ebook }); }} />
                <VoiceSelect {...shared} label="Speech in comics" chosen={view.chosen.comic} otherwise={view.otherwise.comic} onPick={comic => { void save({ comic }); }} />
                <VoiceSelect {...shared} label="Captions in comics" chosen={view.chosen.comicNarrator} otherwise={view.otherwise.comicNarrator} onPick={comicNarrator => { void save({ comicNarrator }); }} />
            </div>
        </section>
    );
}
