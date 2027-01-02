import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { mock, test } from 'node:test';
import { JSDOM } from 'jsdom';

const HTML = readFileSync(new URL('../../Assets/AiChat/index.html', import.meta.url), 'utf8').replace(/<script.*?<\/script>/s, '');
const webview = {
    postMessage: (json) => webview.posts.push(JSON.parse(json)),
    addEventListener: (_, handler) => { webview.handler = handler; },
};
let count = 0;

/** Opens the page like the app does. `stored` is what an earlier visit left in localStorage. */
async function openPage(stored = {}) {
    mock.timers.reset();
    mock.timers.enable({ apis: ['setTimeout'] });
    const { window } = new JSDOM(HTML, { url: 'https://ai-chat.example/index.html' });
    for (const [key, value] of Object.entries(stored)) window.localStorage.setItem(key, value);
    window.chrome = { webview };
    // jsdom knows the element but not these two
    window.HTMLDialogElement.prototype.showModal ??= function () { this.open = true; };
    window.HTMLDialogElement.prototype.close ??= function () { this.open = false; };
    webview.posts = [];
    const copied = [];
    Object.assign(globalThis, {
        window, document: window.document, localStorage: window.localStorage, location: window.location, Option: window.Option,
        CSS: { escape: (text) => text },
    });
    Object.defineProperty(globalThis, 'navigator', { configurable: true, value: { clipboard: { writeText: async (text) => copied.push(text) } } });
    await import(`../../Assets/AiChat/app.js?${count++}`);

    const $ = (id) => window.document.getElementById(id);
    const page = {
        window, $, copied,
        posts: (type) => webview.posts.filter((p) => p.type === type),
        receive: (message) => webview.handler({ data: message }),
        click: (node) => node.click(),
        wait: (ms) => mock.timers.tick(ms),
        button: (text) => [...window.document.querySelectorAll('button')].find((b) => b.textContent === text && !b.hidden),
        type: (text) => { $('input').value = text; $('input').dispatchEvent(new window.Event('input')); },
        press: (options) => $('input').dispatchEvent(new window.KeyboardEvent('keydown', { key: 'Enter', cancelable: true, bubbles: true, ...options })),
        titles: () => [...window.document.querySelectorAll('.session-title')].map((e) => e.textContent),
    };
    return page;
}

const session = (sessionId, more = {}) => ({ sessionId, title: `Chat ${sessionId}`, provider: 'claude', projectId: 'p1', status: 'IDLE', mode: '', lastUsed: '2027-01-01T00:00:00Z', ...more });
const command = (commandId, text, status = 'DONE', reply = '') => ({ commandId, text, status, reply, ts: '' });
const view = (sessionId, data = {}) => ({
    type: 'view', sessionId, reset: true,
    data: {
        projects: [{ projectId: 'p1', name: 'Dự án một' }, { projectId: 'p2', name: 'Dự án hai' }],
        sessions: [session('a'), session('b', { projectId: 'p2', provider: 'codex' })],
        samples: [], active: [], approvals: [], commands: [], outputs: [], ...data,
    },
});
const config = { type: 'config', name: 'Claude', configured: true };
const connection = (state, message = null) => ({ type: 'connection', state, lastContact: null, message });

async function openChat(sessionId, data) {
    const page = await openPage({ session: sessionId });
    page.receive(config);
    page.receive(view(sessionId, data));
    page.receive(connection('ok'));
    page.wait(1000); // a request can be answered once there was time to read it
    return page;
}

test('without a connection the page offers the settings and asks for nothing', async () => {
    const page = await openPage();
    assert.deepEqual(webview.posts, [{ type: 'ready' }]);
    page.receive({ ...config, configured: false });

    assert.match(page.$('blank').textContent, /Chưa kết nối AI Server\./);
    assert.equal(page.$('composer').hidden, true);
    page.click(page.button('Mở Cài đặt'));
    assert.deepEqual(webview.posts, [{ type: 'ready' }, { type: 'openSettings' }]);
});

test('asks once for the chat that was open last', async () => {
    const page = await openPage({ session: 'b' });
    page.receive(config);
    page.receive({ ...config, name: 'Other name' });
    assert.deepEqual(page.posts('open'), [{ type: 'open', sessionId: 'b' }]);
});

test('a chat that is gone gives way to a new chat', async () => {
    const page = await openChat('gone');
    assert.equal(page.$('title').textContent, 'Cuộc chat mới');
    assert.deepEqual(page.posts('open').map((p) => p.sessionId), ['gone', '']);
});

test('no chats yet', async () => {
    const page = await openChat('', { sessions: [] });
    assert.equal(page.$('sessions').textContent, 'Chưa có cuộc chat nào. Tạo cuộc chat đầu tiên.');
});

test('filters by project, names Codex, hides closed chats until asked', async () => {
    const page = await openChat('a', { sessions: [session('a'), session('b', { projectId: 'p2', provider: 'codex' }), session('c', { status: 'CLOSED' })] });
    assert.deepEqual(page.titles(), ['Chat a', 'Chat b']);
    assert.match(page.$('sessions').textContent, /Dự án hai · Codex/);

    page.click(page.$('toggle-closed'));
    assert.deepEqual(page.titles(), ['Chat a', 'Chat b', 'Chat c']);

    page.$('project-filter').value = 'p2';
    page.$('project-filter').dispatchEvent(new page.window.Event('change'));
    assert.deepEqual(page.titles(), ['Chat b']);
});

test('a filter on a project that is gone shows all projects again', async () => {
    const left = [{ projectId: 'p1', name: 'Dự án một' }];
    const page = await openPage({ session: 'a', 'choice:filter': 'p2' });
    page.receive(config);
    page.receive(view('a'));
    assert.deepEqual(page.titles(), ['Chat b']);

    page.receive(view('a', { projects: left }));
    assert.equal(page.$('project-filter').selectedOptions[0]?.textContent, 'Tất cả dự án');
    assert.deepEqual(page.titles(), ['Chat a', 'Chat b']);

    const later = await openPage({ session: 'a', 'choice:filter': 'p2' });
    later.receive(config);
    later.receive(view('a', { projects: left }));
    assert.equal(later.$('project-filter').selectedOptions[0]?.textContent, 'Tất cả dự án');
});

test('a project that is gone is not replaced by another one for a new chat', async () => {
    const page = await openPage({ 'choice:project': 'p2' });
    page.receive(config);
    page.receive(view('', { projects: [{ projectId: 'p1', name: 'Dự án một' }] }));
    assert.equal(page.$('new-project').value, '');
});

test('Escape in an open list closes only that list', async () => {
    const page = await openChat('a');
    const escape = (node) => node.dispatchEvent(new page.window.KeyboardEvent('keydown', { key: 'Escape', bubbles: true }));
    page.click(page.$('toggle-sidebar'));
    escape(page.$('project-filter').options[0]); // has the focus while the list is open
    assert.equal(page.window.document.body.classList.contains('show-sidebar'), true);
    escape(page.$('project-filter'));
    assert.equal(page.window.document.body.classList.contains('show-sidebar'), false);
});

test('a new chat is created with its first message, then opened with what was typed meanwhile', async () => {
    const page = await openChat('');
    page.$('new-project').value = 'p2';
    page.$('new-provider').value = 'codex';
    page.type('xin chào');
    page.press();

    const [sent] = page.posts('send');
    assert.match(sent.commandId, /^[0-9a-f-]{36}$/);
    assert.deepEqual({ ...sent, commandId: '' }, {
        type: 'send', commandId: '', sessionId: '', newSession: { projectId: 'p2', provider: 'codex', title: '' }, text: 'xin chào', approvalId: '',
    });
    page.type('câu thứ hai');
    page.press();
    assert.equal(page.posts('send').length, 1, 'the second message has no chat to go to yet');

    page.receive({ type: 'sendResult', commandId: sent.commandId, ok: true, sessionId: 'n', status: 'PENDING', error: '' });
    assert.equal(page.posts('open').at(-1).sessionId, 'n');
    assert.equal(page.$('input').value, 'câu thứ hai');

    page.receive(view('')); // was on its way before the chat existed
    assert.equal(page.posts('open').at(-1).sessionId, 'n');
    page.click(page.$('new-chat'));
    assert.equal(page.$('input').value, '', 'the text belongs to the created chat');
});

test('Enter sends, Shift+Enter and an unfinished Vietnamese word do not', async () => {
    const page = await openChat('a');
    page.type('chào');
    page.press({ shiftKey: true });
    page.press({ isComposing: true });
    assert.equal(page.posts('send').length, 0);
    page.press();
    assert.equal(page.posts('send').length, 1);
    assert.equal(page.$('input').value, '');
});

test('blocks a message that is too long and says by how much', async () => {
    const page = await openChat('a');
    page.type('x'.repeat(45_012));
    page.press();
    assert.equal(page.posts('send').length, 0);
    assert.equal(page.$('send').disabled, true);
    assert.equal(page.$('overflow').textContent, 'Tin dài quá 12 ký tự');
    page.type('x'.repeat(45_000));
    assert.equal(page.$('send').disabled, false);
});

test('a failed message stays and is sent again with the same id', async () => {
    const page = await openChat('a');
    page.type('hỏi');
    page.press();
    const [first] = page.posts('send');
    page.receive({ type: 'sendResult', commandId: first.commandId, ok: false, sessionId: 'a', status: '', error: 'Mất mạng.' });
    assert.match(page.$('messages').textContent, /hỏi.*Chưa gửi được\. Mất mạng\./);

    page.click(page.button('Gửi lại'));
    assert.deepEqual(page.posts('send')[1], first);
    assert.match(page.$('messages').textContent, /Đang gửi/);
});

test('a message that failed while another chat is open is marked in the list', async () => {
    const page = await openChat('a');
    page.type('hỏi');
    page.press();
    const [sent] = page.posts('send');
    page.click(page.window.document.querySelector('[data-id="b"]'));
    page.receive({ type: 'sendResult', commandId: sent.commandId, ok: false, sessionId: 'a', status: '', error: 'Mất mạng.' });
    assert.match(page.window.document.querySelector('[data-id="a"]').textContent, /chưa gửi/);
});

test('first messages of new chats stay on the new chat screen until they are sent', async () => {
    const page = await openChat('');
    page.type('một');
    page.press();
    const [first] = page.posts('send');
    page.click(page.$('new-chat'));
    assert.equal(page.$('messages').textContent, ''); // another new chat: an empty screen
    page.receive({ type: 'sendResult', commandId: first.commandId, ok: false, sessionId: '', status: '', error: 'Mất mạng.' });
    page.type('hai');
    page.press();
    const second = page.posts('send')[1];
    page.receive({ type: 'sendResult', commandId: second.commandId, ok: false, sessionId: '', status: '', error: 'Mất mạng.' });
    assert.match(page.$('messages').textContent, /một.*Chưa gửi được.*hai.*Chưa gửi được/);

    page.click(page.window.document.querySelector('[data-id="a"]'));
    assert.match(page.$('new-chat').textContent, /chưa gửi/);
    page.click(page.$('new-chat'));
    page.click(page.button('Gửi lại'));
    page.receive({ type: 'sendResult', commandId: first.commandId, ok: true, sessionId: 'n', status: 'PENDING', error: '' });
    assert.equal(page.posts('open').at(-1).sessionId, 'n');
});

test('a chat says that it is loading, and when that failed', async () => {
    const page = await openChat('a');
    page.click(page.window.document.querySelector('[data-id="b"]'));
    assert.match(page.$('blank').textContent, /Đang tải/);
    page.receive(connection('network', 'Mất mạng.'));
    assert.match(page.$('blank').textContent, /Chưa tải được cuộc chat/);
    page.receive(view('b'));
    assert.equal(page.$('blank').hidden, true);
});

test('the refresh button shows that it is working', async () => {
    const page = await openChat('a');
    page.click(page.$('refresh'));
    assert.equal(page.$('refresh').getAttribute('aria-busy'), 'true');
    page.receive(connection('ok'));
    assert.equal(page.$('refresh').getAttribute('aria-busy'), 'false');
});

test('a chosen project that is gone is not replaced by another one', async () => {
    const page = await openChat('');
    page.type('hỏi');
    const projects = [{ projectId: 'p2', name: 'Dự án hai' }];
    page.receive(view('', { projects }));
    page.receive(view('', { projects }));
    assert.equal(page.$('new-project').value, '');
    assert.equal(page.$('send').disabled, true);
});

test('an open list of projects is left alone when nothing changed', async () => {
    const page = await openChat('');
    const option = page.$('new-project').options[0];
    page.receive(view(''));
    assert.equal(page.$('new-project').options[0], option);
});

test('a growing input does not stop following the conversation', async () => {
    const page = await openChat('a');
    const scroller = page.$('scroller');
    let height = 400;
    Object.defineProperties(scroller, { scrollHeight: { value: 1000 }, clientHeight: { get: () => height } });
    Object.defineProperty(page.$('input'), 'scrollHeight', { get: () => { height = 200; return 250; } });
    scroller.scrollTop = 600;
    page.type('nhiều dòng');
    assert.equal(scroller.scrollTop, 1000);
});

test('a message that was on its way when the page closed can be sent again', async () => {
    const page = await openPage({ session: 'a', unsent: JSON.stringify([{ commandId: 'x', sessionId: 'a', newSession: null, approvalId: '', text: 'hỏi', status: 'SENDING', error: '' }]) });
    page.receive(config);
    page.receive(view('a'));
    assert.match(page.$('messages').textContent, /hỏi.*Chưa gửi được\..*Gửi lại/);
});

test('each state has its own text', async () => {
    const page = await openChat('a', { commands: [command('c', 'hỏi', 'PENDING')], active: [{ commandId: 'c', sessionId: 'a', status: 'PENDING' }] });
    assert.match(page.$('messages').textContent, /Chờ AI Server nhận \(có thể tới 1 phút\)/);
    assert.equal(page.$('host').textContent, 'AI Server online');

    page.receive(connection('hostOffline'));
    assert.equal(page.$('notice').textContent, 'AI Server đang offline. Lệnh chờ quá 5 phút sẽ bị từ chối.');
    page.receive(connection('unauthorized', 'Sai mã Client.'));
    assert.match(page.$('notice').textContent, /Sai mã Client\.Mở Cài đặt/);
});

for (const status of ['CLOSED', 'ERROR']) {
    test(`a chat that is ${status} can be opened again`, async () => {
        const page = await openChat('a', { sessions: [session('a', { status })] });
        page.click(page.button('Mở lại'));
        assert.equal(page.posts('send')[0].text, '/resume');
        assert.equal(page.posts('send')[0].sessionId, 'a');
        assert.equal(page.button('Mở lại'), undefined, 'not offered twice');
    });
}

test('a chat that could not be created takes no messages', async () => {
    const page = await openChat('a', { sessions: [session('a', { status: 'ERROR' })], commands: [command('c-new', '/new p claude x', 'FAILED', 'Lỗi')] });
    page.type('hỏi');
    assert.equal(page.$('send').disabled, true);
    assert.match(page.$('notice').textContent, /Không tạo được cuộc chat này/);
});

test('a typed /new that failed does not close the chat it was typed in', async () => {
    const page = await openChat('a', { commands: [command('c', '/new p claude x', 'FAILED', 'Lỗi')] });
    page.type('hỏi');
    assert.equal(page.$('send').disabled, false);
});

test('a request is answered once, also by a double click', async () => {
    const detail = `Chạy lệnh:\n${'x'.repeat(4000)}`;
    const page = await openChat('a', { approvals: [{ approvalId: 'q1', sessionId: 'a', detail }] });
    page.receive(connection('hostOffline'));
    assert.equal(page.$('approval').hidden, false, 'not replaced by the notice');
    assert.equal(page.$('approval-detail').textContent, detail);

    page.click(page.$('approve'));
    page.click(page.$('approve'));
    page.click(page.$('deny'));
    page.type('/no');
    page.press();
    assert.deepEqual(page.posts('send').map((p) => [p.text, p.approvalId, p.sessionId]), [['/ok', 'q1', 'a']]);

    page.receive({ type: 'sendResult', commandId: page.posts('send')[0].commandId, ok: true, sessionId: 'a', status: 'FAILED', error: 'Yêu cầu đã hết hiệu lực' });
    assert.match(page.$('approval').textContent, /Yêu cầu đã hết hiệu lực/);
    page.click(page.$('deny'));
    assert.equal(page.posts('send')[1].text, '/no');
    page.receive(view('a'));
    assert.equal(page.$('approval').hidden, true);
});

test('an answer that was not sent is sent again with the same id', async () => {
    const page = await openChat('a', { approvals: [{ approvalId: 'q1', sessionId: 'a', detail: 'x' }] });
    page.click(page.$('approve'));
    const [first] = page.posts('send');
    page.receive({ type: 'sendResult', commandId: first.commandId, ok: false, sessionId: 'a', status: '', error: 'Mất mạng.' });
    page.click(page.$('approve'));
    assert.deepEqual(page.posts('send')[1], first);
});

test('another chat that waits for approval is marked', async () => {
    const page = await openChat('a', { approvals: [{ approvalId: 'q1', sessionId: 'b', detail: 'x' }] });
    assert.equal(page.$('approval').hidden, true);
    assert.match(page.window.document.querySelector('[data-id="b"]').textContent, /chờ duyệt/);
});

test('stop is only there while a turn runs', async () => {
    const page = await openChat('a');
    assert.equal(page.$('stop').hidden, true);
    page.receive(view('a', { sessions: [session('a', { status: 'RUNNING' })] }));
    page.click(page.$('stop'));
    page.click(page.$('stop'));
    assert.deepEqual(page.posts('send').map((p) => p.text), ['/stop']);
});

const asks = (approvalId, detail = approvalId) => view('a', { approvals: [{ approvalId, sessionId: 'a', detail }] });

test('a request that takes the place of another one cannot be answered by the same click', async () => {
    const page = await openChat('a', { approvals: [{ approvalId: 'q1', sessionId: 'a', detail: 'pytest tests' }] });
    page.$('approval-detail').scrollTop = 50;
    page.receive(asks('q2', 'rm -rf build'));
    page.click(page.$('approve'));
    page.click(page.$('deny'));
    assert.deepEqual(page.posts('send'), []);
    assert.equal(page.$('approval-detail').scrollTop, 0);

    page.receive(asks('q2', 'rm -rf build'));
    page.wait(1000);
    page.click(page.$('approve'));
    assert.deepEqual(page.posts('send').map((p) => p.approvalId), ['q2']);
});

test('a typed answer does not go to a request that came while typing', async () => {
    const page = await openChat('a', { approvals: [{ approvalId: 'q1', sessionId: 'a', detail: 'pytest tests' }] });
    page.type('/o');
    page.receive(asks('q2'));
    page.type('/ok');
    page.press();
    page.wait(1000);
    page.press();
    assert.deepEqual(page.posts('send'), []);
    assert.equal(page.$('input').value, '/ok');
    assert.match(page.$('overflow').textContent, /vừa thay đổi/);

    page.press({ repeat: true }); // the key is still down
    assert.deepEqual(page.posts('send'), []);
    page.press();
    assert.deepEqual(page.posts('send').map((p) => p.approvalId), ['q2']);
    assert.equal(page.$('overflow').textContent, '');
});

test('/ok answers the request that is shown', async () => {
    const page = await openChat('a', { approvals: [{ approvalId: 'q1', sessionId: 'a', detail: 'pytest tests' }] });
    page.type('/ok');
    page.press();
    assert.equal(page.posts('send')[0].approvalId, 'q1');
});

test('every chat keeps its own draft, also after closing the page', async () => {
    const page = await openChat('a');
    page.type('nháp của a');
    page.click(page.window.document.querySelector('[data-id="b"]'));
    assert.equal(page.$('input').value, '');
    page.click(page.window.document.querySelector('[data-id="a"]'));
    assert.equal(page.$('input').value, 'nháp của a');

    const again = await openPage({ ...page.window.localStorage });
    again.receive(config);
    again.receive(view('a'));
    assert.equal(again.$('input').value, 'nháp của a');
});

test('follows new answers only when the reader is at the end', async () => {
    const page = await openChat('a');
    const scroller = page.$('scroller');
    Object.defineProperties(scroller, { scrollHeight: { value: 1000 }, clientHeight: { value: 200 } });
    const answer = (id) => ({ ...view('a', { commands: [command(id, 'hỏi')] }), reset: false });

    scroller.scrollTop = 300;
    page.receive(answer('1'));
    assert.equal(scroller.scrollTop, 300);
    assert.equal(page.$('to-bottom').hidden, false);

    scroller.scrollTop = 800;
    page.receive(answer('2'));
    assert.equal(scroller.scrollTop, 1000);
});

test('draws only the messages that changed', async () => {
    const commands = Array.from({ length: 200 }, (_, i) => command(`c${i}`, `câu ${i}`));
    const page = await openChat('a', { commands });
    const before = [...page.$('messages').children];
    assert.equal(before.length, 200);

    page.receive({ ...view('a', { commands: [command('c199', 'câu 199', 'FAILED', 'Lỗi')] }), reset: false });
    const after = [...page.$('messages').children];
    assert.deepEqual(after.map((node, i) => node === before[i]).indexOf(false), 199);
    assert.match(after[199].textContent, /Lỗi/);
});

test('links go to the app, code can be copied', async () => {
    const page = await openChat('a', {
        commands: [command('c', 'hỏi')],
        outputs: [{ eventId: 'e', commandId: 'c', content: '[trang](https://a.test/x)\n\n```js\nlet a = 1;\n```' }],
    });
    page.click(page.window.document.querySelector('#messages a'));
    assert.deepEqual(page.posts('openLink'), [{ type: 'openLink', url: 'https://a.test/x' }]);

    page.click(page.window.document.querySelector('button.copy'));
    await new Promise(setImmediate);
    assert.equal(page.copied[0].trim(), 'let a = 1;');
    assert.equal(page.window.document.querySelector('button.copy').textContent, 'Đã chép');
});

const samples = [{ name: '/review', description: 'Đọc lại thay đổi' }];
const key = (page, name) => page.press({ key: name });
const options = (page) => [...page.window.document.querySelectorAll('#suggestions [role=option]')].map((o) => o.dataset.name);

test('the list of commands is used with the keyboard', async () => {
    const page = await openChat('a', { samples });
    page.type('/re');
    assert.deepEqual(options(page), ['/resume', '/review']);
    key(page, 'ArrowDown');
    page.press();
    assert.equal(page.$('input').value, '/review ');
    assert.equal(page.$('suggestions').hidden, true);
    assert.equal(page.posts('send').length, 0);

    page.type('/re');
    key(page, 'Escape');
    assert.equal(page.$('suggestions').hidden, true);
});

test('a complete command is sent with one Enter', async () => {
    const page = await openChat('a', { samples });
    page.type('/help');
    page.press();
    assert.deepEqual(page.posts('send').map((p) => p.text), ['/help']);
});

test('Enter uses the highlighted command, also when the text is a command itself', async () => {
    const samples = [{ name: '/review', description: '' }, { name: '/review-pr', description: '' }];
    const page = await openChat('a', { samples });
    page.type('/review');
    page.press({ key: 'ArrowDown' });
    page.press();
    assert.equal(page.$('input').value, '/review-pr ');
    assert.deepEqual(page.posts('send'), []);

    page.type('/mod');
    page.type('/mode');
    assert.equal(page.window.document.querySelector('[aria-selected="true"]').dataset.name, '/mode');
});

test('a command is picked with the mouse', async () => {
    const page = await openChat('a', { samples });
    page.type('/rev');
    page.window.document.querySelector('[data-name="/review"]').dispatchEvent(new page.window.MouseEvent('click', { bubbles: true }));
    assert.equal(page.$('input').value, '/review ');
});

test('a new chat only offers the samples', async () => {
    const page = await openChat('', { samples });
    page.type('/');
    assert.deepEqual(options(page), ['/review']);
});

test('the model is typed, not chosen from a list', async () => {
    const page = await openChat('a');
    page.$('model-name').value = ' opus ';
    page.click(page.$('model-save'));
    assert.deepEqual(page.posts('send').map((p) => p.text), ['/model opus']);
    assert.equal(page.$('model-name').value, '');
    page.click(page.$('model-save'));
    assert.equal(page.posts('send').length, 1);
});

test('the mode shows what is set and can be changed while nothing runs', async () => {
    const page = await openChat('b', { sessions: [session('b', { provider: 'codex', mode: 'read-only' })] });
    const mode = page.$('mode');
    assert.deepEqual([...mode.options].map((o) => o.value), ['read-only', 'workspace-write']);
    assert.equal(mode.value, 'read-only');
    mode.value = 'workspace-write';
    mode.dispatchEvent(new page.window.Event('change'));
    assert.deepEqual(page.posts('send').map((p) => p.text), ['/mode workspace-write']);
    assert.equal(mode.value, 'read-only', 'the AI server may refuse');

    page.receive(view('b', { sessions: [session('b', { provider: 'codex', mode: 'read-only', status: 'RUNNING' })] }));
    assert.equal(mode.disabled, true);
});

test('a mode that is not known yet is shown as the default of the AI server', async () => {
    const page = await openChat('a');
    assert.equal(page.$('mode').selectedOptions[0].textContent, 'Mặc định của AI Server');
    page.click(page.$('new-chat'));
    assert.equal(page.$('chat-options').hidden, true);
});

test('a typed /new opens the chat it created', async () => {
    const page = await openChat('a');
    page.type('/new p1 claude');
    page.press();
    page.receive({ type: 'sendResult', commandId: page.posts('send')[0].commandId, ok: true, sessionId: 'n', status: 'PENDING', error: '' });
    assert.equal(page.posts('open').at(-1).sessionId, 'n');
});

test('a chat is deleted only after it was confirmed, also when it is closed', async () => {
    const page = await openChat('a', { sessions: [session('a', { status: 'CLOSED' }), session('b')] });
    page.click(page.$('delete-chat'));
    assert.equal(page.$('delete-dialog').open, true);
    assert.match(page.$('delete-title').textContent, /Chat a/);
    page.click(page.$('delete-cancel'));
    assert.equal(page.$('delete-dialog').open, false);
    assert.equal(page.posts('send').length, 0);

    page.click(page.$('delete-chat'));
    page.click(page.$('delete-confirm'));
    assert.equal(page.$('delete-dialog').open, false);
    const [sent] = page.posts('send');
    assert.deepEqual([sent.sessionId, sent.text], ['a', '/delete']);
    assert.equal(page.$('delete-chat').disabled, true);
    page.receive({ type: 'sendResult', commandId: sent.commandId, ok: true, sessionId: 'a', status: 'PENDING', error: '' });
    page.receive(view('a', { commands: [command(sent.commandId, '/delete', 'PENDING')] }));
    assert.equal(page.$('delete-chat').disabled, true);

    page.receive(view('a', { sessions: [session('b')] }));
    assert.deepEqual(page.titles(), ['Chat b']);
    assert.equal(page.$('title').textContent, 'Cuộc chat mới');
    assert.equal(page.$('delete-chat').hidden, true, 'a new chat has nothing to delete');
});

test('a chat that could not be deleted can be tried again', async () => {
    const page = await openChat('a', { commands: [command('c1', '/delete', 'FAILED', 'Lệnh quá hạn')] });
    assert.match(page.$('messages').textContent, /Lệnh quá hạn/);
    assert.equal(page.$('delete-chat').disabled, false);
});

test('a typed /delete asks too and keeps the text when it was cancelled', async () => {
    const page = await openChat('a');
    page.type('/delete');
    page.press();
    assert.equal(page.posts('send').length, 0);
    page.click(page.$('delete-cancel'));
    assert.equal(page.$('input').value, '/delete');
    page.press();
    page.click(page.$('delete-confirm'));
    assert.equal(page.posts('send').length, 1);
    assert.equal(page.$('input').value, '');
});

test('the question names a running chat and closes when that chat is gone', async () => {
    const page = await openChat('a', { sessions: [session('a', { status: 'RUNNING' }), session('b')] });
    page.click(page.$('delete-chat'));
    assert.equal(page.$('delete-running').hidden, false);
    page.receive(view('a', { sessions: [session('b')] }));
    assert.equal(page.$('delete-dialog').open, false);
    assert.equal(page.posts('send').length, 0);
});

test('what was being written is not deleted with the button', async () => {
    const page = await openChat('a');
    page.type('đang viết dở');
    page.click(page.$('delete-chat'));
    page.click(page.$('delete-confirm'));
    assert.equal(page.$('input').value, 'đang viết dở');
});

test('the limits of the plan are shown once they are known', async () => {
    const page = await openChat('a');
    assert.equal(page.$('limits').hidden, true); // an older AI server does not tell them

    const hour = 3_600_000;
    const at = (ms) => new Date(Date.now() + ms).toISOString();
    page.receive({ type: 'limits', readAt: at(0), windows: [
        { label: '5 giờ', percent: 81.6, resetsAt: at(hour) },
        { label: 'Tuần', percent: 97, resetsAt: at(-hour) },
        { label: 'Khác', percent: 0, resetsAt: '' },
        { label: 'Mai', percent: 5, resetsAt: at(23 * hour) },
        { label: 'Xa', percent: 5, resetsAt: at(80 * hour) },
    ] });
    assert.equal(page.$('limits').hidden, false);
    const rows = [...page.$('limits-rows').children];
    assert.match(rows[0].textContent, /^5 giờ82%đặt lại /);
    assert.deepEqual([rows[0].querySelector('progress').value, rows[0].querySelector('progress').className], [82, 'high']);
    assert.equal(rows[1].textContent, 'Tuần–đã đặt lại'); // the old number says nothing about the new period
    assert.equal(rows[2].textContent, 'Khác0%chưa dùng');

    assert.match(rows[3].textContent, /đặt lại \d\d:\d\d$/); // also when that is tomorrow
    assert.match(rows[4].textContent, /đặt lại \d\d[-/]\d\d$/);

    page.receive(config); // another Web App may have been entered
    assert.equal(page.$('limits').hidden, true);
});
