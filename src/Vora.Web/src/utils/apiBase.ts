// The API base used when no server is resolved from the vault or the pending-login
// URL. The server's own pages and the API share one address, also on localhost and
// under another port, and the Vite dev server passes /api on, so it is the address
// the page was opened at.
export function defaultApiBaseUrl(): string {
    return import.meta.env.VITE_API_BASE_URL || `${window.location.origin}/api`;
}
