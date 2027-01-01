import { useEffect, useMemo, useState } from 'react';
import {
    smartPlaylistService,
    emptyDefinition,
    emptyRuleGroup,
    type SmartPlaylistRule,
    type SmartPlaylistRuleGroup,
    type SmartPlaylistField,
    type SmartPlaylistOperator,
    type SmartPlaylistSortBy,
    type SmartPlaylistSortDirection,
    type SmartPlaylistMatch,
    type SmartPlaylistDefinition,
    type SmartPlaylistSummaryVM,
    type PlaylistMediaType
} from '../../../api/Music/smartPlaylistService';
import { isReadingPlaylist, readingCount } from '../../../utils/playlistTypes';
import Button from '../../../components/Client/Primitives/Button';
import CloseButton from '../../../components/Client/Primitives/CloseButton';
import IconButton from '../../../components/Client/Primitives/IconButton';
import { Modal } from '../../../components/Common/Modal';
import { SelectField, TextField } from '../../../components/Client/Primitives/Field';

interface Props {
    serverId?: string;
    initialId?: string;
    initialMediaType?: PlaylistMediaType;
    onClose: () => void;
    onSaved: (summary: SmartPlaylistSummaryVM) => void;
}

type FieldKind = 'string' | 'int' | 'date' | 'bool' | 'guid';

interface FieldDef {
    value: SmartPlaylistField;
    label: string;
    kind: FieldKind;
}

const READING_FIELDS: FieldDef[] = [
    { value: 'Title', label: 'Title', kind: 'string' },
    { value: 'Author', label: 'Author', kind: 'string' },
    { value: 'Series', label: 'Series', kind: 'string' },
    { value: 'SeriesNumber', label: 'Number in Series', kind: 'int' },
    { value: 'Publisher', label: 'Publisher', kind: 'string' },
    { value: 'ContentRating', label: 'Content Rating', kind: 'string' },
    { value: 'Year', label: 'Year', kind: 'int' },
    { value: 'IsFinished', label: 'Is Finished', kind: 'bool' },
    { value: 'InProgress', label: 'In Progress', kind: 'bool' },
    { value: 'IsFavorite', label: 'Is a Favorite', kind: 'bool' },
    { value: 'MyRating', label: 'My Rating', kind: 'int' },
    { value: 'AudienceRating', label: 'Audience Rating', kind: 'int' },
    { value: 'PlayCount', label: 'Times Finished', kind: 'int' },
    { value: 'LastPlayedAt', label: 'Last Opened', kind: 'date' },
    { value: 'DateAdded', label: 'Date Added', kind: 'date' }
];

const BOOK_FIELDS: FieldDef[] = [
    { value: 'Genre', label: 'Genre', kind: 'string' },
    { value: 'Language', label: 'Language', kind: 'string' }
];

const FIELDS_BY_TYPE: Record<PlaylistMediaType, FieldDef[]> = {
    Music: [
        { value: 'Title', label: 'Title', kind: 'string' },
        { value: 'Artist', label: 'Artist', kind: 'string' },
        { value: 'AlbumTitle', label: 'Album', kind: 'string' },
        { value: 'AlbumArtist', label: 'Album Artist', kind: 'string' },
        { value: 'Genre', label: 'Genre', kind: 'string' },
        { value: 'ContentRating', label: 'Content Rating', kind: 'string' },
        { value: 'Year', label: 'Year', kind: 'int' },
        { value: 'DurationSeconds', label: 'Duration (seconds)', kind: 'int' },
        { value: 'PlayCount', label: 'Play Count', kind: 'int' },
        { value: 'TrackNumber', label: 'Track Number', kind: 'int' },
        { value: 'DiscNumber', label: 'Disc Number', kind: 'int' },
        { value: 'LastPlayedAt', label: 'Last Played', kind: 'date' },
        { value: 'DateAdded', label: 'Date Added', kind: 'date' },
        { value: 'Liked', label: 'Liked', kind: 'bool' },
        { value: 'IsCompilation', label: 'Is Compilation', kind: 'bool' }
    ],
    Movies: [
        { value: 'Title', label: 'Title', kind: 'string' },
        { value: 'Genre', label: 'Genre', kind: 'string' },
        { value: 'ContentRating', label: 'Content Rating', kind: 'string' },
        { value: 'ReleaseYear', label: 'Year', kind: 'int' },
        { value: 'DurationSeconds', label: 'Duration (seconds)', kind: 'int' },
        { value: 'ServerAdminRating', label: 'Server Admin Rating', kind: 'int' },
        { value: 'MyRating', label: 'My Rating', kind: 'int' },
        { value: 'AudienceRating', label: 'Audience Rating', kind: 'int' },
        { value: 'IsWatched', label: 'Is Watched', kind: 'bool' },
        { value: 'LastPlayedAt', label: 'Last Played', kind: 'date' },
        { value: 'DateAdded', label: 'Date Added', kind: 'date' }
    ],
    Shows: [
        { value: 'Title', label: 'Episode Title', kind: 'string' },
        { value: 'ShowTitle', label: 'Show', kind: 'string' },
        { value: 'Genre', label: 'Genre', kind: 'string' },
        { value: 'Network', label: 'Network', kind: 'string' },
        { value: 'ContentRating', label: 'Content Rating', kind: 'string' },
        { value: 'SeasonNumber', label: 'Season #', kind: 'int' },
        { value: 'EpisodeNumber', label: 'Episode #', kind: 'int' },
        { value: 'ReleaseYear', label: 'Year', kind: 'int' },
        { value: 'DurationSeconds', label: 'Duration (seconds)', kind: 'int' },
        { value: 'ServerAdminRating', label: 'Server Admin Rating', kind: 'int' },
        { value: 'MyRating', label: 'My Rating', kind: 'int' },
        { value: 'AudienceRating', label: 'Audience Rating', kind: 'int' },
        { value: 'IsWatched', label: 'Is Watched', kind: 'bool' },
        { value: 'LastPlayedAt', label: 'Last Played', kind: 'date' },
        { value: 'DateAdded', label: 'Date Added', kind: 'date' }
    ],
    Books: [...READING_FIELDS, ...BOOK_FIELDS, { value: 'PageCount', label: 'Pages', kind: 'int' }],
    Audiobooks: [...READING_FIELDS, ...BOOK_FIELDS, { value: 'Narrator', label: 'Narrator', kind: 'string' }, { value: 'DurationSeconds', label: 'Length (seconds)', kind: 'int' }],
    Comics: [
        ...READING_FIELDS,
        { value: 'StoryArc', label: 'Story Arc', kind: 'string' },
        { value: 'Character', label: 'Character', kind: 'string' },
        { value: 'PageCount', label: 'Pages', kind: 'int' }
    ],
    Mixed: []
};

const readingSorts = (length: string): { value: SmartPlaylistSortBy; label: string }[] => [
    { value: 'Random', label: 'Random' },
    { value: 'Title', label: 'Title' },
    { value: 'Author', label: 'Author' },
    { value: 'Series', label: 'Series' },
    { value: 'Year', label: 'Year' },
    { value: 'DateAdded', label: 'Date Added' },
    { value: 'LastPlayedAt', label: 'Last Opened' },
    { value: 'PlayCount', label: 'Times Finished' },
    { value: 'DurationSeconds', label: length }
];

const SORT_OPTIONS_BY_TYPE: Record<PlaylistMediaType, { value: SmartPlaylistSortBy; label: string }[]> = {
    Music: [
        { value: 'Random', label: 'Random' },
        { value: 'Title', label: 'Title' },
        { value: 'ArtistName', label: 'Artist' },
        { value: 'AlbumTitle', label: 'Album' },
        { value: 'Year', label: 'Year' },
        { value: 'DateAdded', label: 'Date Added' },
        { value: 'LastPlayedAt', label: 'Last Played' },
        { value: 'PlayCount', label: 'Play Count' },
        { value: 'DurationSeconds', label: 'Duration' }
    ],
    Movies: [
        { value: 'Random', label: 'Random' },
        { value: 'Title', label: 'Title' },
        { value: 'Year', label: 'Year' },
        { value: 'DateAdded', label: 'Date Added' },
        { value: 'LastPlayedAt', label: 'Last Played' },
        { value: 'DurationSeconds', label: 'Duration' }
    ],
    Shows: [
        { value: 'Random', label: 'Random' },
        { value: 'Title', label: 'Title' },
        { value: 'Year', label: 'Year' },
        { value: 'DateAdded', label: 'Date Added' },
        { value: 'LastPlayedAt', label: 'Last Played' }
    ],
    Books: readingSorts('Pages'),
    Audiobooks: readingSorts('Length'),
    Comics: readingSorts('Pages'),
    Mixed: [{ value: 'Random', label: 'Random' }]
};

const NAME_EXAMPLES: Record<PlaylistMediaType, string> = {
    Music: 'e.g. Heavy rotation rock',
    Movies: 'e.g. Unwatched sci-fi',
    Shows: 'e.g. Unwatched comedy episodes',
    Books: 'e.g. Unread fantasy',
    Audiobooks: 'e.g. Short listens',
    Comics: 'e.g. Unread this year',
    Mixed: 'e.g. My picks'
};

const STRING_OPS: { value: SmartPlaylistOperator; label: string }[] = [
    { value: 'Equals', label: 'is' },
    { value: 'NotEquals', label: 'is not' },
    { value: 'Contains', label: 'contains' },
    { value: 'NotContains', label: 'does not contain' },
    { value: 'StartsWith', label: 'starts with' },
    { value: 'EndsWith', label: 'ends with' },
    { value: 'IsNull', label: 'is empty' },
    { value: 'IsNotNull', label: 'is not empty' }
];

const INT_OPS: { value: SmartPlaylistOperator; label: string }[] = [
    { value: 'Equals', label: '=' },
    { value: 'NotEquals', label: '≠' },
    { value: 'GreaterThan', label: '>' },
    { value: 'LessThan', label: '<' },
    { value: 'Between', label: 'between' },
    { value: 'IsNull', label: 'is empty' },
    { value: 'IsNotNull', label: 'is not empty' }
];

const DATE_OPS: { value: SmartPlaylistOperator; label: string }[] = [
    { value: 'InLastDays', label: 'in last N days' },
    { value: 'NotInLastDays', label: 'not in last N days' },
    { value: 'GreaterThan', label: 'after' },
    { value: 'LessThan', label: 'before' },
    { value: 'IsNull', label: 'never' },
    { value: 'IsNotNull', label: 'has value' }
];

const BOOL_OPS: { value: SmartPlaylistOperator; label: string }[] = [
    { value: 'Equals', label: 'is' }
];

function getFieldsForType(t: PlaylistMediaType): FieldDef[] {
    return FIELDS_BY_TYPE[t] ?? FIELDS_BY_TYPE.Music;
}

function getOpsForField(field: SmartPlaylistField, fields: FieldDef[]): { value: SmartPlaylistOperator; label: string }[] {
    const def = fields.find(f => f.value === field) ?? fields[0];
    if (!def) return STRING_OPS;
    switch (def.kind) {
        case 'string': return STRING_OPS;
        case 'int': return INT_OPS;
        case 'date': return DATE_OPS;
        case 'bool': return BOOL_OPS;
        case 'guid': return [{ value: 'Equals', label: 'is' }, { value: 'NotEquals', label: 'is not' }];
    }
}

function getFieldKind(field: SmartPlaylistField, fields: FieldDef[]) {
    return fields.find(f => f.value === field)?.kind ?? 'string';
}

function operatorNeedsNoValue(op: SmartPlaylistOperator) {
    return op === 'IsNull' || op === 'IsNotNull';
}

export default function SmartPlaylistEditorModal({ serverId, initialId, initialMediaType = 'Music', onClose, onSaved }: Props) {
    const [name, setName] = useState('');
    const [description, setDescription] = useState('');
    const [mediaType, setMediaType] = useState<PlaylistMediaType>(initialMediaType);
    const [definition, setDefinition] = useState<SmartPlaylistDefinition>(emptyDefinition());

    const [previewCount, setPreviewCount] = useState<number | null>(null);
    const [previewing, setPreviewing] = useState(false);
    const [saving, setSaving] = useState(false);
    const [loading, setLoading] = useState(false);
    const [error, setError] = useState<string | null>(null);

    const fields = useMemo(() => getFieldsForType(mediaType), [mediaType]);
    const sortOptions = useMemo(() => SORT_OPTIONS_BY_TYPE[mediaType] ?? SORT_OPTIONS_BY_TYPE.Music, [mediaType]);

    useEffect(() => {
        if (!initialId) return;
        setLoading(true);
        smartPlaylistService.get(initialId, serverId)
            .then(d => {
                if (!d) return;
                setName(d.name);
                setDescription(d.description ?? '');
                setMediaType(d.mediaType);
                setDefinition(d.definition);
            })
            .catch(err => { console.error(err); setError('Could not load smart playlist.'); })
            .finally(() => setLoading(false));
    }, [initialId, serverId]);

    useEffect(() => {
        let cancelled = false;
        setPreviewing(true);
        const t = setTimeout(() => {
            smartPlaylistService.preview(mediaType, definition, serverId)
                .then(count => { if (!cancelled) setPreviewCount(count); })
                .catch(err => { console.error(err); if (!cancelled) setPreviewCount(null); })
                .finally(() => { if (!cancelled) setPreviewing(false); });
        }, 400);
        return () => { cancelled = true; clearTimeout(t); };
    }, [definition, mediaType, serverId]);

    const updateGroup = (path: number[], updater: (g: SmartPlaylistRuleGroup) => SmartPlaylistRuleGroup) => {
        setDefinition(prev => {
            const root = applyAtPath(prev.root, path, updater);
            return { ...prev, root };
        });
    };

    const addRule = (path: number[]) => {
        const firstField = fields[0]?.value ?? 'Title';
        updateGroup(path, g => ({ ...g, rules: [...g.rules, { field: firstField, operator: 'Contains', value: '' }] }));
    };

    const addGroup = (path: number[]) => {
        updateGroup(path, g => ({ ...g, groups: [...g.groups, emptyRuleGroup()] }));
    };

    const handleSave = async () => {
        if (!name.trim()) { setError('Name is required'); return; }
        setError(null);
        setSaving(true);
        try {
            const request = { name: name.trim(), description: description.trim() || null, mediaType, definition };
            const result = initialId
                ? await smartPlaylistService.update(initialId, request, serverId)
                : await smartPlaylistService.create(request, serverId);
            onSaved(result);
        } catch (err) {
            console.error(err);
            setError('Failed to save. Check console.');
        } finally {
            setSaving(false);
        }
    };

    const typeBadgeColor = mediaType === 'Music' ? 'fuchsia' : mediaType === 'Movies' ? 'sky' : 'amber';

    return (
        <Modal isOpen onClose={onClose} label={initialId ? 'Edit Smart Playlist' : 'New Smart Playlist'} size="4xl" cardClassName="max-h-[90vh] overflow-y-auto">
                <div className="sticky top-0 bg-[var(--vora-bg-raised)] border-b border-[var(--vora-border-subtle)] px-6 py-4 flex items-center justify-between">
                    <h2 className="text-xl font-bold text-[var(--vora-text-primary)] flex items-center gap-2">
                        <span className={`text-${typeBadgeColor}-400`}>⚙</span>
                        {initialId ? 'Edit Smart Playlist' : 'New Smart Playlist'}
                        <span className={`text-xs uppercase tracking-widest font-bold rounded px-2 py-0.5 bg-${typeBadgeColor}-500/20 text-${typeBadgeColor}-300 border border-${typeBadgeColor}-500/30`}>{mediaType}</span>
                    </h2>
                    <CloseButton onClick={onClose} />
                </div>

                <div className="p-6 space-y-6">
                    {loading ? (
                        <div className="text-[var(--vora-text-muted)]">Loading…</div>
                    ) : (
                        <>
                            <div className="grid grid-cols-1 sm:grid-cols-2 gap-4">
                                <div>
                                    <label className="block text-sm font-bold text-[var(--vora-text-muted)] mb-2">Name</label>
                                    <TextField
                                        autoFocus
                                        type="text"
                                        value={name}
                                        onChange={e => setName(e.target.value)}
                                        className="w-full"
                                        placeholder={NAME_EXAMPLES[mediaType]}
                                    />
                                </div>
                                <div>
                                    <label className="block text-sm font-bold text-[var(--vora-text-muted)] mb-2">Description (optional)</label>
                                    <TextField
                                        type="text"
                                        value={description}
                                        onChange={e => setDescription(e.target.value)}
                                        className="w-full"
                                    />
                                </div>
                            </div>

                            <div>
                                <div className="text-sm font-bold text-[var(--vora-text-secondary)] mb-2">Rules</div>
                                <RuleGroupEditor
                                    group={definition.root}
                                    path={[]}
                                    fields={fields}
                                    onAddRule={addRule}
                                    onAddGroup={addGroup}
                                    onUpdate={updateGroup}
                                />
                            </div>

                            <div className="grid grid-cols-1 sm:grid-cols-3 gap-4 pt-4 border-t border-[var(--vora-border-subtle)]">
                                <div>
                                    <label className="block text-xs font-bold text-[var(--vora-text-muted)] uppercase tracking-wide mb-2">Sort by</label>
                                    <SelectField
                                        value={definition.sortBy}
                                        onChange={e => setDefinition(d => ({ ...d, sortBy: e.target.value as SmartPlaylistSortBy }))}
                                        className="w-full"
                                    >
                                        {sortOptions.map(o => <option key={o.value} value={o.value}>{o.label}</option>)}
                                    </SelectField>
                                </div>
                                <div>
                                    <label className="block text-xs font-bold text-[var(--vora-text-muted)] uppercase tracking-wide mb-2">Direction</label>
                                    <SelectField
                                        value={definition.sortDirection}
                                        onChange={e => setDefinition(d => ({ ...d, sortDirection: e.target.value as SmartPlaylistSortDirection }))}
                                        className="w-full"
                                        disabled={definition.sortBy === 'Random'}
                                    >
                                        <option value="Asc">Ascending</option>
                                        <option value="Desc">Descending</option>
                                    </SelectField>
                                </div>
                                <div>
                                    <label className="block text-xs font-bold text-[var(--vora-text-muted)] uppercase tracking-wide mb-2">Limit</label>
                                    <TextField
                                        type="number"
                                        min={0}
                                        max={5000}
                                        value={definition.limit ?? ''}
                                        onChange={e => setDefinition(d => ({ ...d, limit: e.target.value === '' ? undefined : Math.max(0, Number(e.target.value)) }))}
                                        className="w-full"
                                        placeholder="(no limit)"
                                    />
                                </div>
                            </div>

                            <div className="flex items-center gap-3 text-sm text-[var(--vora-text-muted)] pt-2 border-t border-[var(--vora-border-subtle)]">
                                <span>Preview:</span>
                                <span className="font-bold text-[var(--vora-text-primary)]">
                                    {previewing ? '...' : previewCount === null ? '—' : isReadingPlaylist(mediaType) ? readingCount(mediaType, previewCount) : `${previewCount.toLocaleString()} ${mediaType === 'Shows' ? 'episodes' : mediaType === 'Movies' ? 'movies' : 'tracks'}`}
                                </span>
                            </div>

                            {error && <div className="text-[var(--vora-danger-text)] text-sm">{error}</div>}
                        </>
                    )}
                </div>

                <div className="sticky bottom-0 bg-[var(--vora-bg-raised)] border-t border-[var(--vora-border-subtle)] px-6 py-4 flex justify-end gap-3">
                    <Button variant="ghost" size="sm" onClick={onClose} disabled={saving}>Cancel</Button>
                    <Button variant="primary" size="sm" onClick={handleSave} disabled={saving}>
                        {saving ? 'Saving…' : initialId ? 'Save changes' : 'Create'}
                    </Button>
                </div>
        </Modal>
    );
}

interface GroupEditorProps {
    group: SmartPlaylistRuleGroup;
    path: number[];
    fields: FieldDef[];
    onAddRule: (path: number[]) => void;
    onAddGroup: (path: number[]) => void;
    onUpdate: (path: number[], updater: (g: SmartPlaylistRuleGroup) => SmartPlaylistRuleGroup) => void;
}

function RuleGroupEditor({ group, path, fields, onAddRule, onAddGroup, onUpdate }: GroupEditorProps) {
    const indent = path.length === 0 ? '' : 'border-l-2 border-[color-mix(in_srgb,var(--vora-accent-500)_40%,transparent)] pl-4 ml-2';
    return (
        <div className={`${indent} space-y-2`}>
            <div className="flex items-center gap-3 text-sm">
                <span className="text-[var(--vora-text-muted)]">Match</span>
                <SelectField fieldSize="sm"
                    value={group.match}
                    onChange={e => onUpdate(path, g => ({ ...g, match: e.target.value as SmartPlaylistMatch }))}
                >
                    <option value="All">All</option>
                    <option value="Any">Any</option>
                </SelectField>
                <span className="text-[var(--vora-text-muted)]">of the following:</span>
            </div>

            {group.rules.map((rule, idx) => (
                <RuleRow
                    key={`r-${idx}`}
                    rule={rule}
                    fields={fields}
                    onChange={(updater) => onUpdate(path, g => ({ ...g, rules: g.rules.map((r, i) => i === idx ? updater(r) : r) }))}
                    onRemove={() => onUpdate(path, g => ({ ...g, rules: g.rules.filter((_, i) => i !== idx) }))}
                />
            ))}

            {group.groups.map((sub, idx) => (
                <div key={`g-${idx}`} className="relative">
                    <IconButton surface="danger"
                        onClick={() => onUpdate(path, g => ({ ...g, groups: g.groups.filter((_, i) => i !== idx) }))}
                        className="absolute -left-2 top-0 z-10 h-5 w-5 text-xs"
                        title="Remove group"
                    >×</IconButton>
                    <RuleGroupEditor
                        group={sub}
                        path={[...path, idx]}
                        fields={fields}
                        onAddRule={onAddRule}
                        onAddGroup={onAddGroup}
                        onUpdate={onUpdate}
                    />
                </div>
            ))}

            <div className="flex gap-2 pt-1">
                <Button variant="secondary" size="xs" onClick={() => onAddRule(path)}>+ Rule</Button>
                <Button variant="secondary" size="xs" onClick={() => onAddGroup(path)}>+ Group</Button>
            </div>
        </div>
    );
}

interface RuleRowProps {
    rule: SmartPlaylistRule;
    fields: FieldDef[];
    onChange: (updater: (r: SmartPlaylistRule) => SmartPlaylistRule) => void;
    onRemove: () => void;
}

function RuleRow({ rule, fields, onChange, onRemove }: RuleRowProps) {
    const ops = useMemo(() => getOpsForField(rule.field, fields), [rule.field, fields]);
    const kind = getFieldKind(rule.field, fields);
    const noValue = operatorNeedsNoValue(rule.operator);
    const isBetween = rule.operator === 'Between';

    return (
        <div className="flex flex-wrap items-center gap-2 bg-[var(--vora-bg-canvas)]/60 border border-[var(--vora-border-subtle)] rounded px-2 py-2">
            <SelectField fieldSize="sm"
                value={rule.field}
                onChange={e => {
                    const newField = e.target.value as SmartPlaylistField;
                    const newOps = getOpsForField(newField, fields);
                    onChange(r => ({ ...r, field: newField, operator: newOps[0].value, value: getFieldKind(newField, fields) === 'bool' ? 'true' : '', secondValue: undefined }));
                }}
            >
                {fields.map(f => <option key={f.value} value={f.value}>{f.label}</option>)}
            </SelectField>
            <SelectField fieldSize="sm"
                value={rule.operator}
                onChange={e => onChange(r => ({ ...r, operator: e.target.value as SmartPlaylistOperator }))}
            >
                {ops.map(o => <option key={o.value} value={o.value}>{o.label}</option>)}
            </SelectField>

            {!noValue && (
                kind === 'bool' ? (
                    <SelectField fieldSize="sm"
                        value={rule.value ?? 'true'}
                        onChange={e => onChange(r => ({ ...r, value: e.target.value }))}
                    >
                        <option value="true">true</option>
                        <option value="false">false</option>
                    </SelectField>
                ) : kind === 'date' && (rule.operator === 'InLastDays' || rule.operator === 'NotInLastDays') ? (
                    <TextField fieldSize="sm"
                        type="number"
                        min={1}
                        value={rule.value ?? ''}
                        onChange={e => onChange(r => ({ ...r, value: e.target.value }))}
                        className="w-24"
                        placeholder="days"
                    />
                ) : kind === 'date' ? (
                    <TextField fieldSize="sm"
                        type="date"
                        value={rule.value ?? ''}
                        onChange={e => onChange(r => ({ ...r, value: e.target.value }))}
                    />
                ) : kind === 'int' ? (
                    <>
                        <TextField fieldSize="sm"
                            type="number"
                            value={rule.value ?? ''}
                            onChange={e => onChange(r => ({ ...r, value: e.target.value }))}
                            className="w-24"
                        />
                        {isBetween && (
                            <>
                                <span className="text-[var(--vora-text-muted)] text-sm">and</span>
                                <TextField fieldSize="sm"
                                    type="number"
                                    value={rule.secondValue ?? ''}
                                    onChange={e => onChange(r => ({ ...r, secondValue: e.target.value }))}
                                    className="w-24"
                                />
                            </>
                        )}
                    </>
                ) : (
                    <TextField fieldSize="sm"
                        type="text"
                        value={rule.value ?? ''}
                        onChange={e => onChange(r => ({ ...r, value: e.target.value }))}
                        className="flex-1 min-w-[120px]"
                    />
                )
            )}

            <IconButton shape="square" onClick={onRemove} className="ml-auto h-7 w-7 text-[var(--vora-danger-text)]" title="Remove rule">×</IconButton>
        </div>
    );
}

function applyAtPath(group: SmartPlaylistRuleGroup, path: number[], updater: (g: SmartPlaylistRuleGroup) => SmartPlaylistRuleGroup): SmartPlaylistRuleGroup {
    if (path.length === 0) return updater(group);
    const [head, ...rest] = path;
    return {
        ...group,
        groups: group.groups.map((g, i) => i === head ? applyAtPath(g, rest, updater) : g)
    };
}
