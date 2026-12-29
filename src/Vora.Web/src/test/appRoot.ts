export function appRoot(): HTMLElement {
    const root = document.createElement('div');
    root.id = 'root';
    return document.body.appendChild(root);
}
