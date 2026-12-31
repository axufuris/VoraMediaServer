import { useState } from 'react';
import { integrationsService } from '../../../../api/Integrations/integrationsService';
import { useDialog } from '../../../../dialogs';
import Button from '../../../Client/Primitives/Button';
import { webhookErrorMessage } from '../../ExternalConnections/connectionForm';
import { saveFile } from '../integrations';

export default function DownloadApiDescription({ serverId }: { serverId?: string }) {
    const dialog = useDialog();
    const [downloading, setDownloading] = useState(false);

    const download = async () => {
        setDownloading(true);
        try {
            saveFile(await integrationsService.downloadApiDescription(serverId), 'vora-openapi.json');
        } catch (err) {
            await dialog.alert(webhookErrorMessage(err, 'The API description could not be downloaded.'));
        } finally {
            setDownloading(false);
        }
    };

    return (
        <Button type="button" onClick={download} disabled={downloading} size="xs">
            {downloading ? 'Downloading…' : 'Download the API description (OpenAPI)'}
        </Button>
    );
}
