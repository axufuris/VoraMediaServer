import { useState, type ReactNode } from 'react';
import PageHeader from '../Primitives/PageHeader';
import WithInfo from '../Primitives/WithInfo';
import Button from '../../Client/Primitives/Button';
import { TextArea, TextField } from '../../Client/Primitives/Field';
import { TabStrip } from '../../Client/Primitives/Tabs';
import TemplateFieldControl from './TemplateFieldControl';
import type { FieldSection, TemplateField } from './templateFields';
import type { ManifestDraft } from './useManifestDraft';

interface ManifestEditorProps {
    editor: ManifestDraft;
    title: string;
    description: string;
    sections: FieldSection[];
    pictures: ReactNode;
    preview: ReactNode;
    onFieldChanged?: (field: TemplateField) => void;
}

/** The settings of a client template or an admin theme, beside its preview. */
export default function ManifestEditor({ editor, title, description, sections, pictures, preview, onFieldChanged }: ManifestEditorProps) {
    const { draft, saved, complete, check, isChanged, isSaving } = editor;
    const [section, setSection] = useState('details');
    const tabs = [{ key: 'details', label: 'Details' }, ...sections.map(({ key, label }) => ({ key, label })), { key: 'pictures', label: 'Pictures' }];
    const openSection = sections.find(({ key }) => key === section);

    const changeField = (field: TemplateField, value: unknown) => {
        onFieldChanged?.(field);
        editor.changeField(field, value);
    };

    return (
        <div data-vora-page="" className="min-h-full pb-16">
            <PageHeader
                title={draft.name || title}
                description={description}
                actions={(
                    <>
                        <Button type="button" onClick={() => void editor.leave()}>Back</Button>
                        <Button type="button" onClick={() => void editor.save()} disabled={!isChanged || isSaving || Boolean(check?.problem)} variant="primary">
                            {isSaving ? 'Saving…' : 'Save'}
                        </Button>
                    </>
                )}
            />

            <div className="grid grid-cols-1 gap-6 px-8 pt-6 max-md:px-4 xl:grid-cols-[minmax(0,34rem)_minmax(0,1fr)]">
                <div className="min-w-0">
                    <TabStrip tabs={tabs} active={section} onChange={setSection} size="sm" className="flex-wrap" />

                    {check && (check.problem || check.warnings.length > 0) && (
                        <ul
                            role="status"
                            className="m-0 mt-4 list-none space-y-1 rounded-lg p-3 text-sm"
                            style={check.problem
                                ? { background: 'var(--vora-danger-soft)', color: 'var(--vora-danger-text)' }
                                : { background: 'var(--vora-warning-soft)', color: 'var(--vora-warning-text)' }}
                        >
                            {(check.problem ? [check.problem] : check.warnings).map(text => <li key={text}>{text}</li>)}
                        </ul>
                    )}

                    <div className="vora-card mt-4 p-5">
                        {section === 'details' && (
                            <div className="space-y-4">
                                <label className="block text-sm font-medium" style={{ color: 'var(--vora-text-primary)' }}>
                                    Name
                                    <TextField value={draft.name} maxLength={60} onChange={e => editor.change('name', e.target.value)} className="mt-1" />
                                </label>
                                <label className="block text-sm font-medium" style={{ color: 'var(--vora-text-primary)' }}>
                                    Description
                                    <TextArea value={draft.description ?? ''} maxLength={300} rows={3} onChange={e => editor.change('description', e.target.value || undefined)} className="mt-1" />
                                </label>
                            </div>
                        )}

                        {openSection && (
                            <>
                                <p className="m-0 text-sm" style={{ color: 'var(--vora-text-muted)' }}>{openSection.intro}</p>
                                {openSection.groups.map((group, index) => (
                                    <section key={group.title ?? index} className="mt-5">
                                        {group.title && (
                                            <WithInfo label={group.title} info={group.info}>
                                                <h3 className="m-0 mb-1 text-xs font-semibold uppercase tracking-wider" style={{ color: 'var(--vora-text-muted)' }}>{group.title}</h3>
                                            </WithInfo>
                                        )}
                                        {group.fields.map(field => (
                                            <TemplateFieldControl key={field.path} field={field} draft={draft} saved={saved} complete={complete} onChange={value => changeField(field, value)} />
                                        ))}
                                    </section>
                                ))}
                            </>
                        )}

                        {section === 'pictures' && pictures}
                    </div>
                </div>

                <div className="min-w-0">
                    <div className="sticky top-28 max-xl:static">{preview}</div>
                </div>
            </div>
        </div>
    );
}
