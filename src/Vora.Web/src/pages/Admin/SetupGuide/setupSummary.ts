import type { ServerSettings } from '../../../api/System/systemSettingsAdminService';
import type { FeatureFlagsVM } from '../../../api/System/featureFlagsService';
import type { PluginVM } from '../../../api/System/pluginAdminService';
import { findPlugin, hasKeySaved } from './setupContext';
import type { SetupStepId } from './setupSteps';

export type CheckedStepId = 'remote' | 'signin' | 'email' | 'requests' | 'livetv' | 'radio' | 'podcasts' | 'readalong' | 'ai' | 'backups';

export type SetupStatus = Partial<Record<CheckedStepId, boolean>>;

export interface StepOutcome {
    state: 'set' | 'off' | 'skipped';
    label: string;
}

export interface OutcomeInput {
    settings: ServerSettings;
    features: FeatureFlagsVM;
    plugins: PluginVM[];
    status: SetupStatus;
}

const SIGN_UP_LABELS: Record<number, string> = { 0: 'Only you', 1: 'Open', 2: 'PIN', 3: 'Invitations' };

const set = (label = 'Set up'): StepOutcome => ({ state: 'set', label });
const onOff = (value: boolean, offLabel = 'Off'): StepOutcome => value ? set() : { state: 'off', label: offLabel };
const setOrSkipped = (value: boolean, label = 'Skipped'): StepOutcome => value ? set() : { state: 'skipped', label };
const featureWithSource = (enabled: boolean, hasSource: boolean | undefined, emptyLabel: string): StepOutcome =>
    enabled ? setOrSkipped(!!hasSource, emptyLabel) : onOff(false);

export function stepOutcome(id: SetupStepId, { settings, features, plugins, status }: OutcomeInput): StepOutcome {
    const anyKey = (...ids: string[]) => setOrSkipped(ids.some(pluginId => hasKeySaved(plugins, pluginId)));
    const isOn = (pluginId: string) => findPlugin(plugins, pluginId)?.isEnabled ?? false;
    switch (id) {
        case 'scanning': return onOff(settings.enableNightlyScan, 'No nightly scan');
        case 'remote': return onOff(!!status.remote, 'Home only');
        case 'signup': return set(SIGN_UP_LABELS[settings.registrationMode]);
        case 'signin': return setOrSkipped(!!status.signin, 'Passwords only');
        case 'email': return onOff(!!status.email);
        case 'metadata': return anyKey('tmdb_metadata', 'tvdb_metadata');
        case 'artwork': return anyKey('fanart_artwork', 'tmdb_metadata', 'tvdb_metadata');
        case 'ratings': return anyKey('omdb_imdb', 'mdblist_collection_sync', 'tmdb_metadata');
        case 'detection': return onOff(settings.runDetections > 0);
        case 'thumbnails': return onOff(settings.videoThumbnailGeneration > 0);
        case 'requests': return setOrSkipped(!!status.requests);
        case 'subtitles': return anyKey('opensubtitles_search');
        case 'discover': return onOff(features.discoverEnabled);
        case 'livetv': return featureWithSource(features.liveTvEnabled, status.livetv, 'No channels yet');
        case 'radio': return featureWithSource(features.internetRadioEnabled, status.radio, 'No stations yet');
        case 'podcasts': return featureWithSource(features.podcasts, status.podcasts, 'No shows yet');
        case 'lastfm': return onOff(isOn('listenbrainz_listening'));
        case 'lyrics': return onOff(isOn('lrclib_lyrics') || hasKeySaved(plugins, 'genius_lyrics'));
        case 'books': return onOff(isOn('openlibrary_books') || isOn('audnexus_books'));
        case 'comics': return anyKey('metron_comics', 'comicvine_comics');
        case 'readalong': return onOff(!!status.readalong);
        case 'readerapps': return onOff(features.readerApps);
        case 'ai': return setOrSkipped(!!status.ai);
        case 'backups': return onOff(!!status.backups);
        default: return set();
    }
}
