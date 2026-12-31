import { useState } from 'react';
import { templateErrorMessage } from '../../../api/System/clientTemplateService';
import { useDialog } from '../../../dialogs';

/** Runs one change at a time and says why it failed. */
export function useBusyAction() {
    const dialog = useDialog();
    const [isBusy, setIsBusy] = useState(false);

    const run = async (failure: string, work: () => Promise<void>) => {
        setIsBusy(true);
        try {
            await work();
        } catch (err) {
            console.error(failure, err);
            await dialog.alert({ title: failure, message: templateErrorMessage(err), tone: 'danger' });
        } finally {
            setIsBusy(false);
        }
    };

    return { isBusy, run };
}
