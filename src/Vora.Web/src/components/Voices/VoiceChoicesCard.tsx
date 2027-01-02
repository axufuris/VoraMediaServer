import { useEffect, useId, useState } from 'react';
import { voiceService, type VoiceChoices, type VoiceChoicesView, type VoiceOwner, type VoraVoice } from '../../api/Voices/voiceService';
import { useDialog } from '../../dialogs';
import { errorDetail } from '../../utils/apiError';
import { PlayIcon, StopIcon } from '../Client/Primitives/ActionIcons';
import { SelectField } from '../Client/Primitives/Field';
import IconButton from '../Client/Primitives/IconButton';
import { ALOUD_SPEEDS, NORMAL_SPEED } from './aloudSpeed';
import { useVoiceSample } from './useVoiceSample';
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
    isPlaying: boolean;
    onPick: (voice: string | null) => void;
    onListen: (voice: VoraVoice) => void;
}

const LABEL = 'mb-1.5 block text-xs font-semibold uppercase tracking-wider text-[var(--vora-text-muted)]';

function VoiceSelect({ label, voices, chosen, otherwise, isDefault, disabled, isPlaying, onPick, onListen }: VoiceSelectProps) {
    const id = useId();
    const fallback = voices.find(voice => voice.id === otherwise);
    const known = voices.find(voice => voice.id === chosen);
    const heard = known ?? fallback;
    return (
        <div>
            <label htmlFor={id} className={LABEL}>{label}</label>
            <div className="flex items-center gap-2">
                <SelectField id={id} className="min-w-0 flex-1" value={known?.id ?? ''} disabled={disabled} onChange={event => onPick(event.target.value || null)}>
                    <option value="">{isDefault ? "Vora's choice" : 'Server default'}{fallback && ` (${fallback.name})`}</option>
                    {voices.map(voice => <option key={voice.id} value={voice.id}>{voiceLabel(voice)}</option>)}
                </SelectField>
                {heard && (
                    <IconButton type="button" shape="square" surface="raised" className="h-10 w-10 shrink-0" aria-label={isPlaying ? 'Stop' : `Listen to ${heard.name}`} title={isPlaying ? 'Stop' : `Listen to ${heard.name}`} onClick={() => onListen(heard)}>
                        {isPlaying ? <StopIcon size={14} /> : <PlayIcon size={14} />}
                    </IconButton>
                )}
            </div>
        </div>
    );
}

export default function VoiceChoicesCard({ owner, description, serverId }: VoiceChoicesCardProps) {
    const dialog = useDialog();
    const [voices, setVoices] = useState<VoraVoice[]>([]);
    const [view, setView] = useState<VoiceChoicesView | null>(null);
    const [saving, setSaving] = useState(false);
    const sample = useVoiceSample(serverId);
    const speedId = useId();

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
        sample.stop();
        try {
            setView(await voiceService.saveChoices(owner, { ...view.chosen, ...change }, serverId));
        } catch (error) {
            await dialog.alert({ title: "Couldn't save the choice", message: errorDetail(error, 'Try again in a moment.'), tone: 'danger' });
        } finally {
            setSaving(false);
        }
    };

    const isDefault = owner === 'defaults';
    const speed = view.chosen.speed ?? view.otherwise.speed ?? NORMAL_SPEED;

    const listen = async (key: string, voice: VoraVoice) => {
        if (sample.playing === key) {
            sample.stop();
            return;
        }
        try {
            await sample.play(key, voice, speed);
        } catch (error) {
            await dialog.alert({ title: "Couldn't play the voice", message: errorDetail(error, 'Try again in a moment.'), tone: 'danger' });
        }
    };

    const voiceSelect = (key: 'ebook' | 'comic' | 'comicNarrator', label: string) => (
        <VoiceSelect
            label={label} voices={voices} isDefault={isDefault} disabled={saving}
            chosen={view.chosen[key]} otherwise={view.otherwise[key]} isPlaying={sample.playing === key}
            onPick={voice => { void save({ [key]: voice }); }} onListen={voice => { void listen(key, voice); }}
        />
    );
    return (
        <section className="vora-card p-6" aria-label="Voices for reading aloud">
            <h2 className="m-0 mb-1 text-base font-semibold text-[var(--vora-text-primary)]">Voices for reading aloud</h2>
            <p className="m-0 mb-5 text-sm text-[var(--vora-text-muted)]">{description}</p>
            <div className="grid grid-cols-1 gap-5 md:grid-cols-2">
                {voiceSelect('ebook', 'Ebooks')}
                {voiceSelect('comic', 'Speech in comics')}
                {voiceSelect('comicNarrator', 'Captions in comics')}
                {!isDefault && view.otherwise.speed != null && (
                    <div>
                        <label htmlFor={speedId} className={LABEL}>Speed</label>
                        <SelectField id={speedId} className="w-full" value={speed} disabled={saving} onChange={event => { void save({ speed: Number(event.target.value) }); }}>
                            {ALOUD_SPEEDS.map(each => <option key={each} value={each}>{each === NORMAL_SPEED ? 'Normal (1×)' : `${each}×`}</option>)}
                        </SelectField>
                    </div>
                )}
            </div>
        </section>
    );
}
