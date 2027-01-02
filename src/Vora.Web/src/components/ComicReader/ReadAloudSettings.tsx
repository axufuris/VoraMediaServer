import type { ComicReaderSettings } from './comicReaderSettings';
import { ALOUD_SPEEDS } from '../Voices/aloudSpeed';
import { useDeviceVoices } from '../Voices/deviceVoice';
import type { VoraVoices } from '../Voices/useVoraVoices';
import VoicePicker from '../Voices/VoicePicker';
import { Choices, Toggle } from './ReaderOptions';

interface ReadAloudSettingsProps {
    settings: ComicReaderSettings;
    voraVoices?: VoraVoices;
    onChange: (change: Partial<ComicReaderSettings>) => void;
}

const SPEED_CHOICES = ALOUD_SPEEDS.map(speed => ({ value: String(speed), label: `${speed}×` }));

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
