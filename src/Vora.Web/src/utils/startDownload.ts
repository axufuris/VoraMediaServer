export function startDownload(url: string): void {
    const address = new URL(url, window.location.href);
    if (address.protocol !== 'https:' && address.protocol !== 'http:') throw new Error('The server gave an address that is not a web address.');

    const link = document.createElement('a');
    link.href = address.href.replace(/[<>"]/g, encodeURIComponent);
    link.download = '';
    document.body.appendChild(link);
    link.click();
    link.remove();
}
