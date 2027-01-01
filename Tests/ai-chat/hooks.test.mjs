// Runs the scripts that the app injects into websites against a minimal fake page.
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { test } from 'node:test';
import vm from 'node:vm';

const script = (name) => readFileSync(new URL(`../../Assets/Scripts/${name}`, import.meta.url), 'utf8');

function openPage({ title = '', host = 'chat.example', elements = {} } = {}) {
    const sent = [];
    const listeners = {};
    const observers = [];
    class Notification {
        static permission = 'default';
        close() { }
    }
    const titleElement = {};
    const page = {
        console,
        location: { hostname: host },
        Notification,
        chrome: { webview: { postMessage: (raw) => sent.push(JSON.parse(raw)) } },
        setTimeout: (run) => run(),
        clearTimeout() { },
        MutationObserver: class {
            constructor(run) { this.run = run; }
            observe(target) { observers.push({ target, run: this.run }); }
            disconnect() { }
        },
        addEventListener: (type, run) => { listeners[type] = run; },
        document: {
            title,
            documentElement: {},
            addEventListener() { },
            querySelector: (selector) => selector === 'title' ? titleElement : elements[selector] ?? null,
        },
    };
    page.window = page;
    vm.createContext(page);

    return {
        sent,
        page,
        OriginalNotification: Notification,
        run: (name) => vm.runInContext(script(name), page),
        press: (keys) => listeners.keydown({ preventDefault() { }, stopPropagation() { }, ...keys }),
        setTitle(value) {
            page.document.title = value;
            observers.filter((o) => o.target === titleElement).forEach((o) => o.run());
        },
    };
}

test('Alt+3 asks the app for the third tab', () => {
    const web = openPage();
    web.run('shortcuts.js');
    web.press({ altKey: true, key: '3' });
    assert.deepEqual(web.sent, [{ type: 'shortcut', action: 'switchTab', key: '3' }]);
});

test('Alt+F5 asks the app to reload, plain typing sends nothing', () => {
    const web = openPage();
    web.run('shortcuts.js');
    web.press({ key: '3' });
    web.press({ altKey: true, key: 'F5' });
    assert.deepEqual(web.sent, [{ type: 'shortcut', action: 'refreshPage' }]);
});

test('the shortcut script leaves notifications alone', () => {
    const web = openPage({ title: '(3) Chat' });
    web.run('shortcuts.js');
    web.setTitle('(4) Chat');
    assert.equal(web.page.Notification, web.OriginalNotification);
    assert.deepEqual(web.sent, []);
});

test('a website notification is forwarded once', () => {
    const web = openPage();
    web.run('notifications.js');
    new web.page.Notification('a', { body: 'b' });
    assert.deepEqual(web.sent.filter((m) => m.type === 'notification'), [{ type: 'notification', title: 'a', body: 'b', icon: '' }]);
});

test('the unread count comes from the title on any website', () => {
    const web = openPage({ title: '(3) Chat' });
    web.run('notifications.js');
    assert.deepEqual(web.sent, [{ type: 'badge', count: 3 }]);
});

test('unread Mattermost channels are added to the count', () => {
    const group = { querySelectorAll: () => ({ length: 2 }) };
    const web = openPage({ title: '(3) Chat', elements: { '.SidebarChannelGroup[data-rbd-draggable-id^="channels_"]': group } });
    web.run('notifications.js');
    assert.deepEqual(web.sent, [{ type: 'badge', count: 5 }]);
});

test('both scripts work together', () => {
    const web = openPage();
    web.run('shortcuts.js');
    web.run('notifications.js');
    web.press({ altKey: true, key: '1' });
    new web.page.Notification('a', { body: 'b' });
    assert.deepEqual(web.sent.map((m) => m.type), ['badge', 'shortcut', 'notification']);
});
