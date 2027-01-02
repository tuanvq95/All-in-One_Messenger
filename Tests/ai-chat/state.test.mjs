import assert from 'node:assert/strict';
import { test } from 'node:test';
import { initialState, isBusy, messagesOf, pendingApproval, reduce, stopState } from '../../Assets/AiChat/state.js';

const run = (...messages) => messages.reduce(reduce, initialState());
const command = (commandId, text, status = 'DONE', reply = '') => ({ commandId, text, status, reply, ts: '' });
const output = (eventId, commandId, content) => ({ eventId, commandId, content });
const view = (sessionId, data = {}, reset = false) => ({
    type: 'view', sessionId, reset,
    data: { projects: [], sessions: [], samples: [], active: [], approvals: [], commands: [], outputs: [], ...data },
});
const open = (sessionId) => ({ type: 'open', sessionId });
const send = (commandId, text, where = { sessionId: 'a' }) => ({ type: 'send', commandId, text, sessionId: '', newSession: null, ...where });
const NEW = { sessionId: '', newSession: { projectId: 'p', provider: 'claude', title: '' } };
const texts = (state) => messagesOf(state).map((m) => [m.text, m.status]);

test('outputs are joined in order and never doubled', () => {
    const state = run(open('a'),
        view('a', { commands: [command('c1', 'xin chào', 'RUNNING')], outputs: [output('e1', 'c1', '▸ Read a.py'), output('e2', 'c1', 'Một')] }, true),
        view('a', { commands: [command('c1', 'xin chào')], outputs: [output('e2', 'c1', 'Một'), output('e3', 'c1', 'Hai')] }));
    assert.deepEqual(messagesOf(state), [{
        commandId: 'c1', text: 'xin chào', status: 'DONE', reply: '', error: '', approvalId: '',
        parts: [{ kind: 'action', content: '▸ Read a.py' }, { kind: 'text', content: 'Một\n\nHai' }],
    }]);
});

test('what a turn says after an answer stands below that answer', () => {
    const after = (id, commandId, content, last) => ({ ...output(id, commandId, content), after: last });
    const flat = (state) => messagesOf(state).map((m) => [m.text, m.status, m.parts.map((p) => p.content).join('|')]);
    const first = [after('e1', 'c1', 'xin phép', 'c1'), after('e2', 'ok1', 'Đã đồng ý', 'ok1')];
    let state = run(open('a'), view('a', { commands: [command('c1', 'làm', 'RUNNING'), command('ok1', '/ok')], outputs: first }, true));
    assert.deepEqual(flat(state), [['làm', 'DONE', 'xin phép'], ['/ok', 'DONE', 'Đã đồng ý'], ['', 'RUNNING', '']]);

    // Another prompt is queued meanwhile: it does not split the turn
    state = reduce(state, view('a', {
        commands: [command('c1', 'làm', 'FAILED', 'hỏng'), command('ok2', '/ok'), command('c2', 'tiếp', 'PENDING')],
        outputs: [after('e3', 'c1', 'giữa', 'ok1'), after('e4', 'c1', 'cuối', 'c2')],
    }));
    assert.deepEqual(flat(state), [['làm', 'DONE', 'xin phép'], ['/ok', 'DONE', 'Đã đồng ý'], ['', 'DONE', 'giữa'],
        ['/ok', 'DONE', ''], ['', 'FAILED', 'cuối'], ['tiếp', 'PENDING', '']]);
    assert.deepEqual(messagesOf(state).map((m) => m.reply), ['', '', '', '', 'hỏng', '']);
    assert.equal(new Set(messagesOf(state).map((m) => m.commandId)).size, 6);
});

test('only whole action lines are actions', () => {
    const state = run(open('a'), view('a', {
        commands: [command('c1', 'x')],
        outputs: [output('e1', 'c1', '▸ Bash: ls'), output('e2', 'c1', '✗ Không thành công: Bash: ls'), output('e3', 'c1', '▸ mục 1\n▸ mục 2')],
    }));
    assert.deepEqual(messagesOf(state)[0].parts.map((p) => p.kind), ['action', 'action', 'text']);
});

test('a reply cut into pieces by the agent is put back together', () => {
    const state = run(open('a'), view('a', { commands: [command('c1', 'x')], outputs: [output('e1', 'c1', '🙂'.repeat(8000)), output('e2', 'c1', 'tiếp')] }));
    assert.equal(messagesOf(state)[0].parts[0].content, '🙂'.repeat(8000) + 'tiếp');
});

test('a sent message waits, is accepted, then becomes the row of the view', () => {
    let state = run(open('a'), view('a', {}, true), send('c1', 'hello'));
    assert.deepEqual(texts(state), [['hello', 'SENDING']]);
    state = reduce(state, { type: 'sendResult', commandId: 'c1', ok: true, sessionId: 'a', status: 'PENDING', error: '' });
    assert.deepEqual(texts(state), [['hello', 'PENDING']]);
    state = reduce(state, view('a', { commands: [command('c1', 'hello', 'RUNNING')] }));
    assert.deepEqual(texts(state), [['hello', 'RUNNING']]);
});

test('a view can overtake the result of sending', () => {
    const state = run(open('a'), send('c1', 'hello'), view('a', { commands: [command('c1', 'hello', 'RUNNING')] }),
        { type: 'sendResult', commandId: 'c1', ok: true, sessionId: 'a', status: 'PENDING', error: '' });
    assert.deepEqual(texts(state), [['hello', 'RUNNING']]);
});

test('a message that was not sent stays and can be sent again', () => {
    let state = run(open('a'), send('c1', 'hello'), { type: 'sendResult', commandId: 'c1', ok: false, sessionId: 'a', status: '', error: 'Không kết nối được tới Google.' });
    assert.deepEqual([messagesOf(state)[0].status, messagesOf(state)[0].error], ['NOT_SENT', 'Không kết nối được tới Google.']);
    state = reduce(state, view('a', {}, true)); // also after everything was read again
    assert.deepEqual(texts(state), [['hello', 'NOT_SENT']]);
    state = reduce(state, { type: 'resend', commandId: 'c1' });
    assert.deepEqual(texts(state), [['hello', 'SENDING']]);
    state = reduce(state, { type: 'discard', commandId: 'c1' });
    assert.deepEqual(texts(state), []);
});

test('reset and switching clear the old conversation', () => {
    let state = run(open('a'), view('a', { commands: [command('c1', 'cũ')] }, true), view('a', { commands: [command('c2', 'mới')] }, true));
    assert.deepEqual(texts(state), [['mới', 'DONE']]);
    state = reduce(state, open('b'));
    assert.deepEqual(texts(state), []);
});

test('messages of another session are not shown, but its lists are used', () => {
    const state = run(open('b'), view('a', { commands: [command('c1', 'của a')], projects: [{ projectId: 'p', name: 'P' }] }, true));
    assert.deepEqual(texts(state), []);
    assert.equal(state.projects.length, 1);
});

test('messages still being sent belong to their own chat', () => {
    let state = run(open('a'), send('c1', 'của a'), open('b'));
    assert.deepEqual(texts(state), []);
    state = reduce(state, open('a'));
    assert.deepEqual(texts(state), [['của a', 'SENDING']]);
});

test('a new chat opens as soon as it is created', () => {
    let state = run(open(''), send('c1', 'hello', NEW));
    assert.deepEqual(texts(state), [['hello', 'SENDING']]);
    state = reduce(state, { type: 'sendResult', commandId: 'c1', ok: true, sessionId: 's9', status: 'PENDING', error: '' });
    assert.equal(state.sessionId, 's9');
    assert.deepEqual(texts(state), [['hello', 'PENDING']]);
});

test('a new chat does not pull the user back', () => {
    const created = { type: 'sendResult', commandId: 'c1', ok: true, sessionId: 's9', status: 'PENDING', error: '' };
    assert.equal(run(open(''), send('c1', 'hello', NEW), open('b'), created).sessionId, 'b');
    const another = run(open(''), send('c1', 'hello', NEW), open(''));
    assert.deepEqual(texts(another), []); // "new chat" again: an empty screen
    assert.equal(reduce(another, created).sessionId, '');
});

test('a new chat that could not be sent is not lost', () => {
    const state = run(open(''), send('c1', 'hello', NEW), { type: 'sendResult', commandId: 'c1', ok: false, sessionId: null, status: '', error: 'x' });
    assert.deepEqual(texts(state), [['hello', 'NOT_SENT']]);
    assert.deepEqual(state.sending[0].newSession, NEW.newSession);
});

test('creating a chat is only shown when it failed', () => {
    const made = run(open('a'), view('a', { commands: [command('c1-new', '/new p claude Tên'), command('c1', 'hi')], outputs: [output('e1', 'c1-new', 'Đã tạo session')] }));
    assert.deepEqual(texts(made), [['hi', 'DONE']]);
    const typed = run(open('a'), view('a', { commands: [command('c1', '/new p claude Tên')] }));
    assert.equal(messagesOf(typed)[0].text, '/new p claude Tên');
    const failed = run(open('a'), view('a', { commands: [command('c1-new', '/new p claude Tên', 'FAILED', 'Unknown project p')] }));
    assert.deepEqual(messagesOf(failed).map((m) => [m.text, m.reply]), [['Tạo cuộc chat', 'Unknown project p']]);
});

test('output without a command is kept', () => {
    const state = run(open('a'), view('a', { commands: [command('c1', 'hi')], outputs: [output('e1', '', 'lạc')] }));
    assert.deepEqual(messagesOf(state).map((m) => [m.commandId, m.parts.length]), [['', 1], ['c1', 0]]);
});

test('an unchanged message list keeps its objects', () => {
    const state = run(open('a'), view('a', { commands: [command('c1', 'hi')] }));
    const after = reduce(state, { type: 'connection', state: 'ok', lastContact: 'x', message: null });
    assert.equal(after.commands, state.commands);
    assert.equal(reduce(state, { type: 'unknown' }), state);
});

test('connection and config are kept', () => {
    const state = run({ type: 'config', name: 'Trợ lý', configured: true }, { type: 'connection', state: 'hostOffline', lastContact: 't', message: null });
    assert.deepEqual([state.name, state.configured, state.connection.state], ['Trợ lý', true, 'hostOffline']);
});

test('isBusy tells whether the open chat waits for something', () => {
    const active = (sessionId) => view('a', { active: [{ commandId: 'c', sessionId, status: 'RUNNING' }] });
    assert.equal(isBusy(run(open('a'), active('a'))), true);
    assert.equal(isBusy(run(open('a'), active('b'))), false);
    assert.equal(isBusy(run(open('a'), active('b')), 'b'), true);
});

const run2 = (state, ...messages) => messages.reduce(reduce, state);
const approval = (approvalId, sessionId = 'a') => ({ approvalId, sessionId, detail: `chạy ${approvalId}` });
const answer = (commandId, approvalId, text = '/ok') => ({ type: 'send', commandId, sessionId: 'a', newSession: null, text, approvalId });
const result = (commandId, more) => ({ type: 'sendResult', commandId, ok: true, sessionId: 'a', status: 'PENDING', error: '', ...more });
const waiting = (...approvals) => run(open('a'), view('a', { approvals }));

test('the oldest request of the open chat waits for an answer', () => {
    assert.equal(pendingApproval(run(open('a'))), null);
    const state = waiting(approval('q0', 'b'), approval('q1'), approval('q2'));
    assert.deepEqual(pendingApproval(state), { approvalId: 'q1', detail: 'chạy q1', locked: false, error: '' });
});

test('an answered request is locked until it leaves the list', () => {
    let state = reduce(waiting(approval('q1'), approval('q2')), answer('c1', 'q1'));
    assert.equal(pendingApproval(state).locked, true);
    state = run2(state, result('c1'), view('a', { approvals: [approval('q1'), approval('q2')], commands: [command('c1', '/ok', 'DONE')] }, false));
    assert.equal(pendingApproval(state).locked, true, 'the list may be older than the answer');
    state = reduce(state, view('a', { approvals: [approval('q2')] }, false));
    assert.deepEqual([pendingApproval(state).approvalId, pendingApproval(state).locked], ['q2', false]);
});

test('an answer that did not count unlocks the request and says why', () => {
    const sent = reduce(waiting(approval('q1')), answer('c1', 'q1'));
    const expired = reduce(sent, result('c1', { status: 'FAILED', error: 'Yêu cầu đã hết hiệu lực' }));
    assert.deepEqual([pendingApproval(expired).locked, pendingApproval(expired).error], [false, 'Yêu cầu đã hết hiệu lực']);
    const notSent = reduce(sent, result('c1', { ok: false, error: 'Mất mạng.' }));
    assert.deepEqual([pendingApproval(notSent).locked, pendingApproval(notSent).error], [false, 'Mất mạng.']);
    assert.equal(pendingApproval(reduce(notSent, { type: 'resend', commandId: 'c1' })).locked, true);
    const later = run2(sent, result('c1'), view('a', { approvals: [approval('q1')], commands: [command('c1', '/ok', 'FAILED', 'Lỗi')] }, false));
    assert.deepEqual([pendingApproval(later).locked, pendingApproval(later).error], [false, 'Lỗi']);
});

test('after a reload a request stays locked while its answer is on the way', () => {
    const state = run(open('a'), view('a', { approvals: [approval('q1')], commands: [command('c1', '/ok', 'PENDING')] }));
    assert.equal(pendingApproval(state).locked, true);
});

test('stop is possible while a turn runs, once', () => {
    const at = (status, more) => run(open('a'), view('a', { sessions: [{ sessionId: 'a', status }], ...more }));
    assert.equal(stopState(at('IDLE')), 'none');
    assert.equal(stopState(at('IDLE', { active: [{ commandId: 'c', sessionId: 'a', status: 'PENDING' }] })), 'none');
    assert.equal(stopState(at('IDLE', { active: [{ commandId: 'c', sessionId: 'b', status: 'RUNNING' }] })), 'none');
    assert.equal(stopState(at('IDLE', { active: [{ commandId: 'c', sessionId: 'a', status: 'RUNNING' }] })), 'possible');
    assert.equal(stopState(at('PENDING_APPROVAL')), 'possible');
    assert.equal(stopState(at('RUNNING', { commands: [command('c', '/stop', 'PENDING')] })), 'stopping');
    const sent = reduce(at('RUNNING'), { ...answer('c9', '', '/stop') });
    assert.equal(stopState(sent), 'stopping');
    assert.equal(stopState(reduce(sent, result('c9', { ok: false, error: 'x' }))), 'possible');
});
