import Chip from '../Client/Primitives/Chip';
import { useDeviceVoices } from '../Voices/deviceVoice';
import type { VoraVoices } from '../Voices/useVoraVoices';
import VoicePicker from '../Voices/VoicePicker';
import { ALOUD_SPEEDS } from '../Voices/aloudSpeed';
import type { AloudSettings } from './aloudSettings';

interface AloudOptionsProps {
    settings: AloudSettings;
    onChange: (change: Partial<AloudSettings>) => void;
    voraVoices?: VoraVoices;
    language?: string;
}

export default function AloudOptions({ settings, onChange, voraVoices, language }: AloudOptionsProps) {
    const deviceVoices = useDeviceVoices().filter(voice => !language || voice.lang.toLowerCase().startsWith(language));
    const fromVora = language ? undefined : voraVoices;
    return (
        <section aria-label="Read along" className="flex flex-col gap-5">
            <h3 className="text-sm font-semibold">Read along</h3>
            <div role="group" aria-label="Speed" className="flex flex-col gap-2">
                <span className="text-sm text-[var(--vora-text-secondary)]">Speed</span>
                <div className="flex flex-wrap gap-2">
                    {ALOUD_SPEEDS.map(speed => (
                        <Chip key={speed} type="button" size="sm" selected={settings.speed === speed} aria-pressed={settings.speed === speed} onClick={() => onChange({ speed })}>{speed}×</Chip>
                    ))}
                </div>
            </div>
            {(fromVora !== undefined || deviceVoices.length > 1) && <VoicePicker label="Voice" deviceVoices={deviceVoices} voraVoices={fromVora} value={settings.voice} onPick={voice => onChange({ voice })} />}
        </section>
    );
}
