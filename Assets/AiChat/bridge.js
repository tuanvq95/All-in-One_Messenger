// The only way out of this page: text messages to ClaudePage.cs. The page itself cannot use the network.
const host = window.chrome?.webview;

export function post(message) {
    host?.postMessage(JSON.stringify(message));
}

export function listen(handler) {
    host?.addEventListener('message', (event) => handler(event.data));
}
