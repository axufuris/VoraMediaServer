import { useId } from 'react';
import { SelectField } from '../Client/Primitives/Field';
import { SPEEDS, type ComicReaderSettings } from './comicReaderSettings';
import { useDeviceVoices } from './deviceVoice';
import { Choices, Toggle } from './ReaderOptions';

interface ReadAloudSettingsProps {
    settings: ComicReaderSettings;
    onChange: (change: Partial<ComicReaderSettings>) => void;
}

const SPEED_CHOICES = SPEEDS.map(speed => ({ value: String(speed), label: `${speed}×` }));

function VoicePicker({ label, voices, value, onPick }: { label: string; voices: SpeechSynthesisVoice[]; value: string; onPick: (voice: string) => void }) {
    const id = useId();
    return (
        <div className="flex flex-col gap-2">
            <label htmlFor={id} className="text-sm text-[var(--vora-text-secondary)]">{label}</label>
            <SelectField id={id} fieldSize="sm" value={voices.some(voice => voice.voiceURI === value) ? value : ''} onChange={event => onPick(event.target.value)}>
                <option value="">Automatic</option>
                {voices.map(voice => <option key={voice.voiceURI} value={voice.voiceURI}>{voice.name}</option>)}
            </SelectField>
        </div>
    );
}

export default function ReadAloudSettings({ settings, onChange }: ReadAloudSettingsProps) {
    const voices = useDeviceVoices();
    return (
        <section aria-label="Read aloud" className="flex flex-col gap-5 border-t border-[var(--vora-border-subtle)] pt-5">
            <h3 className="text-sm font-semibold">Read aloud</h3>
            <Choices label="Speed" options={SPEED_CHOICES} value={String(settings.speed)} onPick={speed => onChange({ speed: Number(speed) })} />
            {voices.length > 1 && (
                <>
                    <VoicePicker label="Voice for captions" voices={voices} value={settings.narratorVoice} onPick={narratorVoice => onChange({ narratorVoice })} />
                    <VoicePicker label="Voice for speech" voices={voices} value={settings.dialogueVoice} onPick={dialogueVoice => onChange({ dialogueVoice })} />
                </>
            )}
            <Toggle label="Read sound effects" checked={settings.readSounds} onChange={readSounds => onChange({ readSounds })} />
        </section>
    );
}
