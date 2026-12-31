import { useEffect, useMemo, useState } from 'react';
import { templateErrorMessage, type TemplateCheckVM } from '../../../api/System/clientTemplateService';
import { useDialog } from '../../../dialogs';
import { colorFamily } from '../../../theme/templateColors';
import { isToken, readSetting, withSetting } from '../../../theme/templateDraft';
import type { PartialThemeManifest, ThemeManifest } from '../../../theme/types';
import type { TemplateField } from './templateFields';

const CHECK_DELAY_MS = 500;

export interface SavedManifest {
    manifest: PartialThemeManifest | null;
    revision?: string | null;
}

/** What the server does for a client template or an admin theme. Keep it the same object between renders. */
export interface ManifestStore {
    check: (manifest: PartialThemeManifest) => Promise<TemplateCheckVM>;
    load: (id: string) => Promise<SavedManifest>;
    update: (id: string, manifest: PartialThemeManifest, revision: string | null | undefined) => Promise<SavedManifest>;
    addPicture: (id: string, file: File) => Promise<string>;
    complete: (manifest: PartialThemeManifest) => ThemeManifest;
}

export interface ManifestDraft {
    noun: string;
    saved: PartialThemeManifest;
    draft: PartialThemeManifest;
    complete: ThemeManifest;
    check: TemplateCheckVM | null;
    isChanged: boolean;
    isSaving: boolean;
    change: (path: string, value: unknown) => void;
    /** Also changes the shades that go with a main color. `undefined` undoes. */
    changeField: (field: TemplateField, value: unknown) => void;
    upload: (file: File) => Promise<string | null>;
    save: () => Promise<void>;
    /** Asks first when there are changes. */
    leave: () => Promise<void>;
}

export function useManifestDraft({ noun, manifest, revision, store, onBack }: {
    noun: string;
    manifest: PartialThemeManifest;
    revision: string | null | undefined;
    store: ManifestStore;
    onBack: () => void;
}): ManifestDraft {
    const dialog = useDialog();
    const [saved, setSaved] = useState({ manifest, revision });
    const [draft, setDraft] = useState(manifest);
    const [check, setCheck] = useState<TemplateCheckVM | null>(null);
    const [isSaving, setIsSaving] = useState(false);

    const isChanged = draft !== saved.manifest;
    const complete = useMemo(() => store.complete(draft), [draft, store]);

    useEffect(() => {
        let cancelled = false;
        const timer = window.setTimeout(() => {
            store.check(draft)
                .then(result => { if (!cancelled) setCheck(result); })
                .catch(err => console.warn(`Failed to check the ${noun}`, err));
        }, CHECK_DELAY_MS);
        return () => {
            cancelled = true;
            window.clearTimeout(timer);
        };
    }, [draft, store, noun]);

    useEffect(() => {
        if (!isChanged) return;
        const warn = (e: BeforeUnloadEvent) => e.preventDefault();
        window.addEventListener('beforeunload', warn);
        return () => window.removeEventListener('beforeunload', warn);
    }, [isChanged]);

    const change = (path: string, value: unknown) => setDraft(current => withSetting(current, path, value));

    const changeField = (field: TemplateField, value: unknown) => {
        if (field.kind === 'flag') {
            setDraft(current => field.options.reduce((next, { name }) => withSetting(next, `${field.path}.${name}`, name === value || undefined), current));
            return;
        }
        const back = (path: string) => isToken(path) ? readSetting(saved.manifest, path) : undefined;
        if (field.kind !== 'color' || !field.main) return change(field.path, value ?? back(field.path));
        const family = colorFamily(field.main, (value as string | undefined) ?? complete.tokens.colors[field.main], complete.tokens.colors);
        setDraft(current => {
            let next = current;
            for (const [name, shade] of Object.entries(family.colors)) next = withSetting(next, `tokens.colors.${name}`, value === undefined ? back(`tokens.colors.${name}`) : shade);
            for (const [name, shade] of Object.entries(family.misc ?? {})) next = withSetting(next, `tokens.misc.${name}`, value === undefined ? back(`tokens.misc.${name}`) : shade);
            return next;
        });
    };

    const upload = async (file: File): Promise<string | null> => {
        try {
            return await store.addPicture(draft.id, file);
        } catch (err) {
            await dialog.alert({ title: 'Could not add the picture', message: templateErrorMessage(err), tone: 'danger' });
            return null;
        }
    };

    const show = (item: SavedManifest) => {
        if (!item.manifest) return;
        setSaved({ manifest: item.manifest, revision: item.revision });
        setDraft(item.manifest);
    };

    const save = async () => {
        setIsSaving(true);
        try {
            show(await store.update(draft.id, draft, saved.revision));
        } catch (err) {
            if ((err as { response?: { status?: number } }).response?.status !== 409) {
                await dialog.alert({ title: `Could not save the ${noun}`, message: templateErrorMessage(err), tone: 'danger' });
                return;
            }
            const reload = await dialog.confirm({
                title: `Someone else changed this ${noun}`,
                message: 'It was saved from another window after you opened it. Load the newer one? Your changes here are lost.',
                confirmText: 'Load the newer one',
                cancelText: 'Keep mine open',
            });
            if (reload) show(await store.load(draft.id));
        } finally {
            setIsSaving(false);
        }
    };

    const leave = async () => {
        const ok = !isChanged || await dialog.confirm({
            title: 'Leave without saving?',
            message: `Your changes to this ${noun} are lost.`,
            confirmText: 'Leave',
            tone: 'danger',
        });
        if (ok) onBack();
    };

    return { noun, saved: saved.manifest, draft, complete, check, isChanged, isSaving, change, changeField, upload, save, leave };
}
