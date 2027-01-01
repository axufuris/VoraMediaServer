import type { ProviderOptionDto } from '../../../api/Discovery/requestAdminService';
import { SelectField } from '../../Client/Primitives/Field';
import Checkbox from '../Primitives/Checkbox';
import FieldLabel from '../Primitives/FieldLabel';
import { requestTypesOf, sameRequestType } from '../Requests/requestTypes';
import { keepsOwnFolders, offersSearchOnAdd, READING_SERVER_TEXT as TEXT } from './requestServerText';

type Settings = Record<string, string | number | boolean>;

interface ReadingServerFieldsProps {
    providerId: string;
    mediaType: string;
    settings: Settings;
    onChange: (settings: Settings) => void;
    qualityProfiles: ProviderOptionDto[];
    rootFolders: ProviderOptionDto[];
}

const FORMATS = [
    { type: 'EBook', name: 'E-book', folder: 'ebookRootFolderPath', profile: 'ebookQualityProfileId', addsOther: 'ebookRequestAddsAudiobook', addsLabel: 'An e-book request also asks for the audiobook' },
    { type: 'Audiobook', name: 'Audiobook', folder: 'audiobookRootFolderPath', profile: 'audiobookQualityProfileId', addsOther: 'audiobookRequestAddsEbook', addsLabel: 'An audiobook request also asks for the e-book' },
];

const forType = (options: ProviderOptionDto[], type: string) =>
    options.filter(option => !option.mediaTypes?.length || option.mediaTypes.some(t => sameRequestType(t, type)));

export default function ReadingServerFields({ providerId, mediaType, settings, onChange, qualityProfiles, rootFolders }: ReadingServerFieldsProps) {
    const set = (key: string, value: string | number | boolean | undefined) => {
        const next = { ...settings };
        if (value === undefined) delete next[key];
        else next[key] = value;
        onChange(next);
    };

    const check = (key: string, label: string, hint: string, whenUnset = false) => (
        <label key={key} className="flex cursor-pointer select-none items-start gap-3">
            <Checkbox checked={typeof settings[key] === 'boolean' ? settings[key] : whenUnset} onChange={e => set(key, e.target.checked)} className="mt-0.5" />
            <span className="min-w-0">
                <span className="block text-sm text-[var(--vora-text-primary)]">{label}</span>
                <span className="block text-xs text-[var(--vora-text-muted)]">{hint}</span>
            </span>
        </label>
    );

    const pick = (key: string, label: string, info: string, options: ProviderOptionDto[], valueOf: (option: ProviderOptionDto) => string, asNumber = false) => {
        const saved = settings[key] === undefined ? '' : String(settings[key]);
        return (
            <div key={key}>
                <FieldLabel htmlFor={key} info={info} infoLabel={label}>{label}</FieldLabel>
                <SelectField id={key} value={saved} onChange={e => set(key, e.target.value === '' ? undefined : asNumber ? Number(e.target.value) : e.target.value)}>
                    <option value="">{TEXT.serversChoice}</option>
                    {saved && !options.some(option => valueOf(option) === saved) && <option value={saved}>{saved} (test the connection to load names)</option>}
                    {options.map(option => <option key={option.id} value={valueOf(option)}>{option.name}</option>)}
                </SelectField>
            </div>
        );
    };

    if (!offersSearchOnAdd(providerId)) return <p className="text-sm text-[var(--vora-text-muted)]">{TEXT.ownSearch}</p>;

    if (sameRequestType(mediaType, 'Comic')) {
        return (
            <div className="space-y-5">
                {pick('rootFolderId', 'Root folder', TEXT.rootFolder, rootFolders, option => option.id)}
                {check('monitorNewIssues', 'Keep up with new issues', TEXT.monitorNewIssues, true)}
            </div>
        );
    }

    const hasOwnFolders = keepsOwnFolders(providerId);
    const taken = requestTypesOf(mediaType);
    const formats = FORMATS.filter(format => taken.some(type => sameRequestType(type, format.type)));
    return (
        <div className="space-y-5">
            {hasOwnFolders && <p className="text-sm text-[var(--vora-text-muted)]">{TEXT.ownFolders}</p>}
            {!hasOwnFolders && <div className="grid grid-cols-2 gap-4 max-md:grid-cols-1">
                {formats.flatMap(format => [
                    pick(format.folder, `${format.name} root folder`, TEXT.rootFolder, forType(rootFolders, format.type), option => option.name),
                    pick(format.profile, `${format.name} quality profile`, TEXT.qualityProfile, forType(qualityProfiles, format.type), option => option.id, true),
                ])}
            </div>}
            {formats.length > 1 && (
                <>
                    {formats.map(format => check(format.addsOther, format.addsLabel, TEXT.addsOther))}
                    {check('letPersonChoose', 'Let people choose the format', TEXT.letPersonChoose)}
                </>
            )}
            {!hasOwnFolders && check('monitorNewBooks', 'Also follow the author’s new books', TEXT.monitorNewBooks)}
        </div>
    );
}
