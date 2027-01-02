import { getDesktopBridge } from '../desktop/desktopPlayback';

const removeServiceWorkers = async (): Promise<void> => {
    for (const registration of await navigator.serviceWorker.getRegistrations()) await registration.unregister();
};

export function registerServiceWorker(): void {
    if (!import.meta.env.PROD || !window.isSecureContext || !('serviceWorker' in navigator)) return;
    if (getDesktopBridge()?.downloads) {
        removeServiceWorkers().catch(error => console.warn('Vora could not remove its service worker', error));
        return;
    }

    navigator.serviceWorker.register('/sw.js').catch(error => {
        console.warn('Vora could not register its service worker. Check that /sw.js is reachable through your reverse proxy.', error);
    });
}
