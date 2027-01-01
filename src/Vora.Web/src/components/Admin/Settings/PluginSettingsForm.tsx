import { useEffect, useState, useCallback } from 'react';
import { systemSettingsAdminService, type PluginSettingField } from '../../../api/System/systemSettingsAdminService';
import FolderPathInput from '../FolderBrowser/FolderPathInput';
import { linkify } from '../../../utils/linkify';
import Button from '../../Client/Primitives/Button';
import { SelectField, TextArea, TextField } from '../../Client/Primitives/Field';
import Checkbox from '../Primitives/Checkbox';
import ScheduleZoneNote from '../Primitives/ScheduleZoneNote';

interface PluginSettingsFormProps {
    serverId?: string;
    pluginId: string;
    pluginName: string;
    supportsConnectionTest?: boolean;
    showModal: (title: string, message: string, isError?: boolean) => void;
    onAfterChange?: () => void;
}

export default function PluginSettingsForm({ serverId, pluginId, pluginName, supportsConnectionTest, showModal, onAfterChange }: PluginSettingsFormProps) {
    const [fields, setFields] = useState<PluginSettingField[]>([]);
    const [values, setValues] = useState<Record<string, string>>({});
    const [isSaving, setIsSaving] = useState(false);
    const [isLoading, setIsLoading] = useState(true);
    const [isTesting, setIsTesting] = useState(false);
    const [testResult, setTestResult] = useState<{ success: boolean; message: string } | null>(null);

    const loadSettings = useCallback(async () => {
        try {
            const loaded = await systemSettingsAdminService.getPluginSettings(pluginId, serverId);
            setFields(loaded);
            const valuesMap: Record<string, string> = {};
            loaded.forEach(f => valuesMap[f.key] = f.value);
            setValues(valuesMap);
        } catch {
            showModal('Error', `Failed to load settings for ${pluginName}.`, true);
        } finally {
            setIsLoading(false);
        }
    }, [pluginId, pluginName, serverId, showModal]);

    useEffect(() => {
        loadSettings();
    }, [loadSettings]);

    const configurableFields = fields.filter(f => f.key.trim().toLowerCase() !== 'is_enabled');

    const handleValueChange = (key: string, value: string) => {
        setValues(prev => ({ ...prev, [key]: value }));
        setTestResult(null);
    };

    const handleTest = async () => {
        setIsTesting(true);
        setTestResult(null);
        try {
            const payload: Record<string, string> = {};
            configurableFields.forEach(f => { payload[f.key] = values[f.key] ?? ''; });
            const result = await systemSettingsAdminService.testPluginConnection(pluginId, payload, serverId);
            setTestResult(result);
        } catch {
            setTestResult({ success: false, message: 'The connection test could not be run.' });
        } finally {
            setIsTesting(false);
        }
    };

    const handleSave = async (e: React.SyntheticEvent) => {
        e.preventDefault();
        setIsSaving(true);
        try {
            const payload: Record<string, string> = {};
            configurableFields.forEach(f => { payload[f.key] = values[f.key] ?? ''; });
            await systemSettingsAdminService.updatePluginSettings(pluginId, payload, serverId);
            showModal('Success', `${pluginName} settings saved.`);
            onAfterChange?.();
        } catch {
            showModal('Error', `Failed to save settings for ${pluginName}.`, true);
        } finally {
            setIsSaving(false);
        }
    };

    if (isLoading) return <div className="vora-skeleton h-16" />;

    if (configurableFields.length === 0) {
        return <p className="text-xs text-[var(--vora-text-muted)] italic">This plugin has no configurable settings.</p>;
    }

    return (
        <form onSubmit={handleSave} className="space-y-4">
            {configurableFields.map(field => (
                <div key={field.key}>
                    <label className="block text-xs font-bold text-[var(--vora-text-secondary)] mb-0.5">
                        {field.label}
                        {field.required && <span className="text-[var(--vora-danger-text)] ml-0.5" title="Required">*</span>}
                    </label>
                    {field.description && <p className="text-[11px] text-[var(--vora-text-muted)] mb-1.5">{linkify(field.description)}</p>}
                    {field.type === 'boolean' || field.type === 'checkbox' ? (
                        <label className="flex items-center gap-2 cursor-pointer w-max">
                            <Checkbox
                                checked={values[field.key] === 'true'}
                                onChange={e => handleValueChange(field.key, e.target.checked ? 'true' : 'false')}
                            />
                            <span className="text-xs text-[var(--vora-text-secondary)] font-medium">{values[field.key] === 'true' ? 'On' : 'Off'}</span>
                        </label>
                    ) : field.type === 'folder' || field.type === 'directory' || field.type === 'path' ? (
                        <FolderPathInput
                            value={values[field.key] || ''}
                            onChange={v => handleValueChange(field.key, v)}
                            serverId={serverId}
                            modalTitle={`Select folder for ${field.label}`}
                        />
                    ) : field.type === 'textarea' ? (
                        <TextArea
                            value={values[field.key] || ''}
                            onChange={e => handleValueChange(field.key, e.target.value)}
                            rows={4}
                            placeholder={field.placeholder || undefined}
                            className="resize-y"
                        />
                    ) : field.type === 'select' ? (
                        <SelectField
                            value={values[field.key] || ''}
                            onChange={e => handleValueChange(field.key, e.target.value)}
                        >
                            {!field.options.includes(values[field.key] || '') && (
                                <option value={values[field.key] || ''}>{values[field.key] || 'Select…'}</option>
                            )}
                            {field.options.map(opt => (
                                <option key={opt} value={opt}>{opt}</option>
                            ))}
                        </SelectField>
                    ) : (
                        <TextField
                            type={field.type === 'model' ? 'text' : field.type}
                            value={values[field.key] || ''}
                            onChange={e => handleValueChange(field.key, e.target.value)}
                            placeholder={field.placeholder || undefined}
                        />
                    )}
                    <ScheduleZoneNote setIn={field.timeZone} />
                </div>
            ))}
            <div className="pt-1 flex items-center gap-2">
                <Button type="submit" disabled={isSaving} variant="primary" size="xs">
                    {isSaving ? 'Saving…' : 'Save settings'}
                </Button>
                {supportsConnectionTest && (
                    <Button
                        type="button"
                        onClick={handleTest}
                        disabled={isTesting}
                        size="xs"
                    >
                        {isTesting ? 'Testing…' : 'Test connection'}
                    </Button>
                )}
            </div>
            {testResult && (
                <p className={`text-xs flex items-start gap-1.5 ${testResult.success ? 'text-[var(--vora-success-text)]' : 'text-[var(--vora-danger-text)]'}`}>
                    <span aria-hidden>{testResult.success ? '✓' : '✕'}</span>
                    <span>{testResult.message}</span>
                </p>
            )}
        </form>
    );
}
