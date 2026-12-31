import type { RemoteAccessStatus } from '../../../api/System/remoteAccessService';

export type RemoteTone = 'ok' | 'warn' | 'error' | 'info' | 'neutral';

export interface RemoteSummary {
    tone: RemoteTone;
    title: string;
    detail: string | null;
    reason: string | null;
}

function hostOf(url: string | null | undefined): string | null {
    if (!url) return null;
    try {
        return new URL(/^[a-z][a-z0-9+.-]*:\/\//i.test(url) ? url : `https://${url}`).hostname.toLowerCase();
    } catch {
        return null;
    }
}

export function isTailscaleAddress(url: string | null | undefined): boolean {
    const host = hostOf(url);
    return host !== null && host.endsWith('.ts.net');
}

export function homeAddressBeside(externalUrl: string | null | undefined, pageOrigin: string): string | null {
    const pageHost = hostOf(pageOrigin);
    if (!pageHost || pageHost === hostOf(externalUrl)) return null;
    return pageOrigin;
}

export function tailscaleCheckAdvice(url: string, homeAddress: string | null): string {
    const home = homeAddress ? ` At home, devices can keep using ${homeAddress}, which is faster.` : '';
    return `Vora can't open ${url} from inside its own Docker container, so it can't test it for you. That doesn't affect anyone else. To check it, open the address on a phone with Wi-Fi off (Tailscale Funnel), or on a device signed in to your tailnet (Tailscale Serve).${home}`;
}

export function proxyCheckAdvice(url: string): string {
    return `Vora couldn't open ${url} from inside the server. People outside may still reach it: many routers and tunnels don't let a server reach its own public address. Open it on a phone with Wi-Fi off to check.`;
}

export function summarizeRemoteAccess(status: RemoteAccessStatus, homeAddress: string | null): RemoteSummary {
    const reason = status.reachabilityProblem?.trim() || null;

    if (!status.isEnabled) {
        return { tone: 'neutral', title: 'Remote access is disabled', detail: null, reason: null };
    }

    if (status.reachable) {
        return {
            tone: 'ok',
            title: 'Fully accessible outside your network',
            detail: status.accessUrl ? `Reachable at ${status.accessUrl}` : null,
            reason: null,
        };
    }

    if (status.externalUrl) {
        if (isTailscaleAddress(status.externalUrl)) {
            return { tone: 'info', title: 'Using Tailscale', detail: tailscaleCheckAdvice(status.externalUrl, homeAddress), reason };
        }
        return { tone: 'warn', title: "Couldn't check your public address", detail: proxyCheckAdvice(status.externalUrl), reason };
    }

    if (status.upnpSupported || status.manuallySpecifyPort) {
        return {
            tone: 'warn',
            title: 'Port is set up, but not verified',
            detail: "Vora couldn't confirm the port is reachable from the internet. It may still work — a self-test from inside can fail if your router doesn't loop traffic back.",
            reason,
        };
    }

    return { tone: 'error', title: 'Not accessible outside your network', detail: status.errorMessage || null, reason };
}
