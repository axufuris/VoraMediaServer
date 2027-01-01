import { useId } from 'react';
import { SelectField } from '../Client/Primitives/Field';
import { hasDeviceVoice } from './deviceVoice';
import { DEVICE_VOICE, VORA_VOICE } from './useSpeaker';
import type { VoraVoices } from './useVoraVoices';
import { voiceLabel } from './voiceLabel';

interface VoicePickerProps {
    label: string;
    deviceVoices: SpeechSynthesisVoice[];
    voraVoices?: VoraVoices;
    value: string;
    onPick: (voice: string) => void;
}

export default function VoicePicker({ label, deviceVoices, voraVoices, value, onPick }: VoicePickerProps) {
    const id = useId();
    const fromVora = voraVoices?.list.voices.map(voice => ({ value: VORA_VOICE + voice.id, label: voiceLabel(voice) })) ?? [];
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
