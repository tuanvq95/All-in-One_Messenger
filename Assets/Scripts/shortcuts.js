// Injected into every website: keyboard shortcuts of the app.
(function () {
    if (window.__allMessengerShortcuts) return;
    window.__allMessengerShortcuts = true;

    function postShortcut(action, key) {
        try {
            window.chrome.webview.postMessage(JSON.stringify({ type: "shortcut", action, key }));
        } catch (e) {
            console.warn("[AllMessenger] postMessage failed:", e);
        }
    }

    window.addEventListener('keydown', function (e) {
        var alt = e.altKey, ctrl = e.ctrlKey;

        // Alt+0..9
        if (alt && e.key >= '0' && e.key <= '9') {
            postShortcut('switchTab', e.key);
            e.preventDefault();
            e.stopPropagation();
            return;
        }

        // Alt+` (backquote)
        if (alt && e.key === '`') {
            postShortcut('nextTab');
            e.preventDefault();
            e.stopPropagation();
        }

        // Ctrl+Tab / Ctrl+Shift+Tab
        if (ctrl && e.key === '`') {
            postShortcut('prevTab');
            e.preventDefault();
            e.stopPropagation();
            return;
        }

        // refresh page
        if (alt && e.key === 'F5') {
            postShortcut('refreshPage');
            e.preventDefault();
            e.stopPropagation();
            return;
        }
    }, true);
})();
