import type { VoraVoice } from '../../api/Voices/voiceService';

const ACCENTS: Record<string, string> = { 'en-US': 'American', 'en-GB': 'British' };

export const voiceLabel = (voice: VoraVoice): string => `${voice.name} (${ACCENTS[voice.language] ?? voice.language})`;
