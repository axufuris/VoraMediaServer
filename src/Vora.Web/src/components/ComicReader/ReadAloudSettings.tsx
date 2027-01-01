import { useId } from 'react';
import { SelectField } from '../Client/Primitives/Field';
import { SPEEDS, type ComicReaderSettings } from './comicReaderSettings';
import { hasDeviceVoice, useDeviceVoices } from '../Voices/deviceVoice';
import { DEVICE_VOICE, VORA_VOICE } from '../Voices/useSpeaker';
import type { VoraVoices } from '../Voices/useVoraVoices';
import { Choices, Toggle } from './ReaderOptions';

interface ReadAloudSettingsProps {
    settings: ComicReaderSettings;
    voraVoices?: VoraVoices;
    onChange: (change: Partial<ComicReaderSettings>) => void;
}

const SPEED_CHOICES = SPEEDS.map(speed => ({ value: String(speed), label: `${speed}×` }));

const ACCENTS: Record<string, string> = { 'en-US': 'American', 'en-GB': 'British' };

interface VoicePickerProps {
    label: string;
    deviceVoices: SpeechSynthesisVoice[];
    voraVoices?: VoraVoices;
    value: string;
    onPick: (voice: string) => void;
}

function VoicePicker({ label, deviceVoices, voraVoices, value, onPick }: VoicePickerProps) {
    const id = useId();
    const fromVora = voraVoices?.list.voices.map(voice => ({ value: VORA_VOICE + voice.id, label: `${voice.name} (${ACCENTS[voice.language] ?? voice.language})` })) ?? [];
    const fromDevice = [
        ...fromVora.length > 0 && hasDeviceVoice() ? [{ value: DEVICE_VOICE, label: "The device's usual voice" }] : [],
        ...deviceVoices.map(voice => ({ value: voice.voiceURI, label: voice.name })),
    ];
    const isKnown = [...fromVora, ...fromDevice].some(voice => voice.value === value);
    return (
        <div className="flex flex-col gap-2">
            <label htmlFor={id} className="text-sm text-[var(--vora-text-secondary)]">{label}</label>
            <SelectField id={id} fieldSize="sm" value={isKnown ? value : ''} onChange={event => onPick(event.target.value)}>
                <option value="">Automatic</option>
                {[{ name: "Vora's voices", voices: fromVora }, { name: 'This device', voices: fromDevice }].filter(group => group.voices.length > 0).map(group => (
                    <optgroup key={group.name} label={group.name}>
                        {group.voices.map(voice => <option key={voice.value} value={voice.value}>{voice.label}</option>)}
                    </optgroup>
                ))}
            </SelectField>
        </div>
    );
}

export default function ReadAloudSettings({ settings, voraVoices, onChange }: ReadAloudSettingsProps) {
    const voices = useDeviceVoices();
    return (
        <section aria-label="Read aloud" className="flex flex-col gap-5 border-t border-[var(--vora-border-subtle)] pt-5">
            <h3 className="text-sm font-semibold">Read aloud</h3>
            <Choices label="Speed" options={SPEED_CHOICES} value={String(settings.speed)} onPick={speed => onChange({ speed: Number(speed) })} />
            {(voraVoices !== undefined || voices.length > 1) && (
                <>
                    <VoicePicker label="Voice for captions" deviceVoices={voices} voraVoices={voraVoices} value={settings.narratorVoice} onPick={narratorVoice => onChange({ narratorVoice })} />
                    <VoicePicker label="Voice for speech" deviceVoices={voices} voraVoices={voraVoices} value={settings.dialogueVoice} onPick={dialogueVoice => onChange({ dialogueVoice })} />
                </>
            )}
            <Toggle label="Read sound effects" checked={settings.readSounds} onChange={readSounds => onChange({ readSounds })} />
        </section>
    );
}
