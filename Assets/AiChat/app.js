import { listen, post } from './bridge.js';
import { modesFor, suggest } from './commands.js';
import { renderMarkdown } from './render.js';
import { createsSession, hasUnsent, initialState, isBusy, isDeleting, messagesOf, pendingApproval, reduce, stopState } from './state.js';
import * as store from './storage.js';

const MAX_TEXT_LENGTH = 45_000; // a cell of the sheet, see Config.js in remote-ai-cli
const ANSWER = /^\/(ok|no)(\s|$)/;
const TIME_TO_READ = 800; // ms before a request that has just appeared can be answered
const PROVIDERS = { claude: 'Claude', codex: 'Codex' };
const STATUS_TEXT = {
    SENDING: 'Đang gửi...',
    PENDING: 'Chờ AI Server nhận (có thể tới 1 phút)',
    CLAIMED: 'AI Server đã nhận',
    RUNNING: 'Đang chạy...',
};

const $ = (id) => document.getElementById(id);
let state = initialState();
let isOpened = false; // the app has been asked for a session
let showsClosed = false;
let suggestions = [];
let suggestedFor = ''; // the text they belong to
let picked = 0; // index in suggestions
let isListClosed = false; // by the user, until the text changes
let drawnApproval = ''; // id of the request on the card
let isApprovalNew = false; // appeared only just now
let typedFor = null; // id of the request that was shown when the "/" was typed
let hasApprovalChanged = false; // since then
let chatToDelete = null; // { sessionId, isTyped } while the page asks whether to delete it

// ── Changes ─────────────────────────────────────────────────────────────────

function update(message) {
    const before = state;
    state = reduce(state, message);
    if (state === before) return;

    if (state.sending !== before.sending) store.saveUnsent(state.sending);
    if (state.sessionId !== before.sessionId) {
        store.saveSession(state.sessionId);
        if (message.type === 'sendResult') {
            // A new chat got its session: whatever was typed meanwhile moves along
            store.saveDraft(state.sessionId, $('input').value);
            store.saveDraft('', '');
        }
        loadDraft();
    }
    render(before);
}

function receive(message) {
    const before = state;
    const sent = message.type === 'sendResult' ? state.sending.find((s) => s.commandId === message.commandId) : null;
    update(message);
    if (message.type === 'connection') $('refresh').ariaBusy = 'false';

    if (message.type === 'config' && state.configured && !isOpened) {
        open(store.loadSession());
    } else if (message.type === 'sendResult' && state.sessionId !== before.sessionId) {
        post({ type: 'open', sessionId: state.sessionId });
    } else if (message.ok && /^\/new\s/.test(sent?.text ?? '') && sent.sessionId === state.sessionId && message.sessionId !== state.sessionId) {
        open(message.sessionId); // a typed /new belongs to the chat it created
    } else if (message.type === 'view' && message.sessionId === state.sessionId && state.sessionId && !state.sessions.some((s) => s.sessionId === state.sessionId)) {
        open(''); // not on this sheet (any more)
    }
}

function open(sessionId) {
    isOpened = true;
    store.saveDraft(state.sessionId, $('input').value);
    update({ type: 'open', sessionId });
    post({ type: 'open', sessionId });
    document.body.classList.remove('show-sidebar');
    scrollToBottom();
    $('input').focus();
}

function send(text) {
    const newSession = state.sessionId ? null : { projectId: $('new-project').value, provider: $('new-provider').value, title: '' };
    const approvalId = ANSWER.test(text) ? pendingApproval(state)?.approvalId ?? '' : '';
    const message = { commandId: crypto.randomUUID(), sessionId: state.sessionId, newSession, text, approvalId };
    update({ type: 'send', ...message });
    post({ type: 'send', ...message });
    scrollToBottom();
}

function resend(commandId) {
    const { sessionId, newSession, text, approvalId } = state.sending.find((s) => s.commandId === commandId);
    update({ type: 'resend', commandId });
    post({ type: 'send', commandId, sessionId, newSession, text, approvalId }); // same id: never runs twice
}

function answer(text) {
    const approval = pendingApproval(state);
    if (!approval || approval.locked) return;
    const unsent = state.sending.find((s) => s.approvalId === approval.approvalId && s.status === 'NOT_SENT');
    if (unsent?.text === text) {
        resend(unsent.commandId);
        return;
    }
    if (unsent) update({ type: 'discard', commandId: unsent.commandId });
    send(text);
}

function stop() {
    if (stopState(state) === 'possible') send('/stop');
}

function askDelete(isTyped) {
    const session = currentSession();
    if (!session || isDeleting(state)) return;
    chatToDelete = { sessionId: session.sessionId, isTyped };
    $('delete-title').textContent = `Xóa “${sessionTitle(session)}”?`;
    $('delete-text').textContent = 'Lịch sử của cuộc chat sẽ bị xóa khỏi app, Google Sheet và AI Server. '
        + `Bản gốc do ${providerName(session.provider)} lưu trên AI Server vẫn còn.`;
    $('delete-dialog').showModal();
    renderDelete();
}

function confirmDelete() {
    const { isTyped } = chatToDelete;
    $('delete-dialog').close();
    if (isTyped) clearInput();
    send('/delete');
}

// ── What is possible now ────────────────────────────────────────────────────

const currentSession = () => state.sessions.find((s) => s.sessionId === state.sessionId);
const couldNotBeCreated = () => state.commands.some((c) => createsSession(c) && c.status === 'FAILED');

function canSend() {
    const text = $('input').value.trim();
    if (!text || text.length > MAX_TEXT_LENGTH || !state.configured || !state.loaded || isDeleting(state)) return false;
    if (ANSWER.test(text) && (isApprovalNew || pendingApproval(state)?.locked)) return false;
    if (state.sessionId) return currentSession()?.status !== 'CLOSED' && !couldNotBeCreated();
    return $('new-project').value !== '' && !state.sending.some((s) => s.commandId === state.newChatId && s.status === 'SENDING');
}

const approvalShown = () => pendingApproval(state)?.approvalId ?? '';

function noteTypedCommand() {
    hasApprovalChanged = false;
    if (!$('input').value.trimStart().startsWith('/')) typedFor = null;
    else typedFor ??= approvalShown();
}

function submitInput() {
    if (!canSend()) return;
    const text = $('input').value.trim();
    if (ANSWER.test(text) && typedFor !== approvalShown()) {
        typedFor = approvalShown();
        hasApprovalChanged = true;
        renderComposer();
        return;
    }
    if (text === '/delete' && state.sessionId) {
        askDelete(true);
        return;
    }
    clearInput();
    send(text);
    fitInput();
}

function clearInput() {
    $('input').value = '';
    noteTypedCommand();
    store.saveDraft(state.sessionId, '');
}

// ── Commands, model, mode ────────────────────────────────────────────────────

function updateSuggestions() {
    const text = $('input').value;
    const samples = state.samples.map(({ name, description }) => ({ name, description }));
    const found = isListClosed ? [] : suggest(text, samples, state.sessionId ? undefined : []);
    const isSameText = text === suggestedFor;
    suggestedFor = text;
    if (JSON.stringify(found) === JSON.stringify(suggestions)) {
        if (!isSameText) pickExact(text);
        return;
    }
    suggestions = found;
    $('suggestions').replaceChildren(...found.map(({ name, description }, index) => {
        const option = element('div', 'suggestion');
        option.id = `suggestion-${index}`;
        option.role = 'option';
        option.dataset.name = name;
        option.append(element('span', 'suggestion-name', name), element('span', 'suggestion-description', description));
        return option;
    }));
    pickExact(text);
}

function pickExact(text) {
    picked = Math.max(0, suggestions.findIndex((s) => s.name === text));
    renderPicked();
}

function renderPicked() {
    const isOpen = suggestions.length > 0;
    $('suggestions').hidden = !isOpen;
    $('input').ariaExpanded = String(isOpen);
    if (isOpen) $('input').setAttribute('aria-activedescendant', `suggestion-${picked}`);
    else $('input').removeAttribute('aria-activedescendant');
    [...$('suggestions').children].forEach((option, index) => {
        option.ariaSelected = String(index === picked);
        if (index === picked) option.scrollIntoView?.({ block: 'nearest' });
    });
}

function closeSuggestions() {
    isListClosed = true;
    updateSuggestions();
}

function pick(name) {
    $('input').value = `${name} `;
    store.saveDraft(state.sessionId, $('input').value);
    fitInput();
}

/** True when the key was meant for the list. */
function useKeyInList(key) {
    if (suggestions.length === 0) return false;
    if (key === 'ArrowDown' || key === 'ArrowUp') {
        picked = (picked + (key === 'ArrowDown' ? 1 : suggestions.length - 1)) % suggestions.length;
        renderPicked();
    } else if (key === 'Escape') {
        closeSuggestions();
    } else if (key === 'Tab' || (key === 'Enter' && suggestions[picked].name !== $('input').value)) {
        pick(suggestions[picked].name);
    } else {
        return false;
    }
    return true;
}

function saveModel() {
    const name = $('model-name').value.trim();
    if (!name || !state.sessionId) return;
    $('model-name').value = '';
    $('model-panel').hidePopover?.();
    send(`/model ${name}`);
}

function saveMode() {
    const mode = $('mode').value;
    renderChatOptions(); // shows the new mode once the AI server has accepted it
    if (mode) send(`/mode ${mode}`);
}

function renderChatOptions() {
    const session = currentSession();
    const isUsable = session && session.status !== 'CLOSED' && !couldNotBeCreated();
    $('chat-options').hidden = !isUsable;
    if (!isUsable) return;

    const modes = modesFor(session.provider).map((mode) => [mode, mode]);
    if (!modes.some(([mode]) => mode === session.mode)) modes.unshift([session.mode, session.mode || 'Mặc định của AI Server']);
    fillSelect($('mode'), modes, session.mode);
    $('mode').value = session.mode;
    $('mode').disabled = isBusy(state);
    $('mode').title = isBusy(state) ? 'Đổi được khi cuộc chat không chạy' : '';
}

// ── Drawing ─────────────────────────────────────────────────────────────────

function element(tag, className, text) {
    const node = document.createElement(tag);
    if (className) node.className = className;
    if (text !== undefined) node.textContent = text;
    return node;
}

function button(text, onClick, className = 'secondary') {
    const node = element('button', className, text);
    node.type = 'button';
    node.addEventListener('click', onClick);
    return node;
}

const openSettings = () => post({ type: 'openSettings' });
function refresh() {
    $('refresh').ariaBusy = 'true'; // until the app reports the connection
    post({ type: 'refresh' });
}
const sessionTitle = (session) => session?.title || 'Cuộc chat chưa có tên';
const projectName = (projectId) => state.projects.find((p) => p.projectId === projectId)?.name || projectId;
const providerName = (provider) => PROVIDERS[provider] ?? provider;

function render(before = {}) {
    document.title = state.name || 'Chat';
    if (state.projects !== before.projects) renderProjects();
    if (state.sessions !== before.sessions || state.active !== before.active || state.sessionId !== before.sessionId
        || state.sending !== before.sending || state.approvals !== before.approvals) renderSessions();
    renderLimits();
    renderHeader();

    const wasAtBottom = isAtBottom();
    renderBlank();
    $('messages').hidden = state.configured === false;
    if (state.commands !== before.commands || state.outputs !== before.outputs || state.sending !== before.sending
        || state.sessionId !== before.sessionId) {
        renderMessages();
    }
    renderApproval();
    renderNotice();
    renderComposer();
    if (wasAtBottom) scrollToBottom();
    renderToBottom();
}

/** A selected value that is gone leaves the select empty: another one must be chosen by the user. */
function fillSelect(select, options, selected) {
    const key = JSON.stringify(options);
    if (select.dataset.key === key) return; // it may be open right now
    select.dataset.key = key;
    for (const option of [...select.options]) option.remove(); // not the button that shows the selected one
    select.append(...options.map(([value, text]) => new Option(text, value)));
    select.value = selected || (options[0]?.[0] ?? '');
}

function renderProjects() {
    const projects = state.projects.map((p) => [p.projectId, p.name || p.projectId]);
    fillSelect($('project-filter'), [['', 'Tất cả dự án'], ...projects], $('project-filter').value || store.loadChoice('filter'));
    if ($('project-filter').selectedIndex < 0) $('project-filter').value = ''; // the project is gone: show all
    fillSelect($('new-project'), projects, $('new-project').value || store.loadChoice('project'));
    if ($('new-project').value) store.saveChoice('project', $('new-project').value);
}

function renderSessions() {
    const filter = $('project-filter').value;
    const inProject = state.sessions
        .filter((s) => !filter || s.projectId === filter)
        .sort((a, b) => (a.lastUsed < b.lastUsed ? 1 : a.lastUsed > b.lastUsed ? -1 : 0));
    const isHidden = (s) => s.status === 'CLOSED' && !showsClosed && s.sessionId !== state.sessionId;
    const closedCount = inProject.filter((s) => s.status === 'CLOSED').length;

    const rows = inProject.filter((s) => !isHidden(s)).map((session) => {
        const row = element('button', 'session');
        row.type = 'button';
        row.dataset.id = session.sessionId;
        if (session.sessionId === state.sessionId) row.setAttribute('aria-current', 'true');
        if (session.status === 'CLOSED') row.classList.add('closed');

        const [mark, label] = sessionMark(session);
        const details = element('span', 'session-details');
        details.append(element('span', 'session-project', projectName(session.projectId)),
            element('span', '', [providerName(session.provider), label ?? shortTime(session.lastUsed)].map((text) => ` · ${text}`).join('')));
        row.append(element('span', 'session-title', sessionTitle(session)), details);
        row.title = `${sessionTitle(session)}\n${projectName(session.projectId)}`;
        if (mark) row.append(element('span', `mark ${mark}`));
        return row;
    });

    if (rows.length === 0 && state.loaded) {
        rows.push(element('p', 'hint', filter ? 'Dự án này chưa có cuộc chat nào.' : 'Chưa có cuộc chat nào. Tạo cuộc chat đầu tiên.'));
    }
    $('new-chat-unsent').hidden = !hasUnsent(state, '');

    const focused = document.activeElement?.dataset?.id;
    $('sessions').replaceChildren(...rows);
    if (focused) $('sessions').querySelector(`[data-id="${CSS.escape(focused)}"]`)?.focus();

    $('toggle-closed').hidden = closedCount === 0;
    $('toggle-closed').textContent = showsClosed ? 'Ẩn cuộc chat đã đóng' : `Hiện ${closedCount} cuộc chat đã đóng`;
}

function sessionMark(session) {
    if (hasUnsent(state, session.sessionId)) return ['failed', 'chưa gửi'];
    if (session.status === 'PENDING_APPROVAL' || state.approvals.some((a) => a.sessionId === session.sessionId)) return ['waiting', 'chờ duyệt'];
    if (session.status === 'ERROR') return ['failed', 'lỗi'];
    return isBusy(state, session.sessionId) ? ['busy', 'đang chạy'] : [];
}

function shortTime(iso) {
    const time = new Date(iso);
    if (!iso || Number.isNaN(time.getTime())) return '';
    return time.toDateString() === new Date().toDateString()
        ? time.toLocaleTimeString('vi', { hour: '2-digit', minute: '2-digit' })
        : time.toLocaleDateString('vi', { day: '2-digit', month: '2-digit' });
}

/** The time within a day, also after midnight: a date alone would not help there. */
function resetTime(iso) {
    const time = new Date(iso);
    return time - Date.now() < 24 * 3_600_000 ? time.toLocaleTimeString('vi', { hour: '2-digit', minute: '2-digit' }) : shortTime(iso);
}

function renderLimits() {
    const limits = state.configured ? state.limits : null;
    $('limits').hidden = !limits;
    if (!limits) return;

    $('limits-time').textContent = `lúc ${shortTime(limits.readAt)}`;
    $('limits-rows').replaceChildren(...limits.windows.map(({ label, percent, resetsAt }) => {
        const isOver = resetsAt !== '' && new Date(resetsAt) <= new Date(); // the number belongs to the period before
        const used = isOver ? 0 : Math.round(percent);
        const row = element('div', 'limit');
        const bar = element('progress', used >= 95 ? 'full' : used >= 80 ? 'high' : '');
        bar.max = 100;
        bar.value = used;
        bar.ariaLabel = `${label}: đã dùng`;
        const reset = isOver ? 'đã đặt lại' : resetsAt ? `đặt lại ${resetTime(resetsAt)}` : 'chưa dùng';
        row.append(element('span', '', label), bar, element('span', 'limit-used', isOver ? '–' : `${used}%`), element('span', 'limit-reset', reset));
        return row;
    }));
}

function renderHeader() {
    const session = currentSession();
    $('title').textContent = state.sessionId ? (state.loaded ? sessionTitle(session) : '') : 'Cuộc chat mới';
    $('title').title = $('title').textContent;
    $('subtitle').textContent = session ? [projectName(session.projectId), providerName(session.provider)].filter(Boolean).join(' · ') : '';

    const [className, text] = {
        ok: ['online', 'AI Server online'],
        hostOffline: ['offline', 'AI Server offline'],
        network: ['offline', 'Mất kết nối'],
    }[state.connection.state] ?? ['', ''];
    $('host').className = className;
    $('host').textContent = text;
    renderDelete();
}

function renderDelete() {
    const session = currentSession();
    $('delete-chat').hidden = !session;
    $('delete-chat').disabled = isDeleting(state);
    $('delete-chat').title = isDeleting(state) ? 'Đang xóa...' : 'Xóa cuộc chat';
    if (!$('delete-dialog').open) return;
    if (session?.sessionId !== chatToDelete.sessionId) $('delete-dialog').close(); // deleted elsewhere
    $('delete-running').hidden = !isBusy(state);
}

function renderBlank() {
    const blank = $('blank');
    const isWaiting = !state.loaded || (!state.isSessionLoaded && messagesOf(state).length === 0);
    let content = null;
    if (state.configured === false || (!state.loaded && ['notConfigured', 'unauthorized'].includes(state.connection.state))) {
        content = [element('h2', '', 'Chưa kết nối AI Server.'),
            element('p', '', state.connection.message ?? 'Nhập link Web App và mã CLIENT_TOKEN trong Cài đặt.'),
            button('Mở Cài đặt', openSettings, 'primary')];
    } else if (isWaiting && state.connection.state === 'network') {
        content = [element('h2', '', 'Chưa tải được cuộc chat.'), element('p', '', state.connection.message ?? ''), button('Thử lại', refresh, 'primary')];
    } else if (isWaiting) {
        content = [element('p', 'hint', 'Đang tải...')];
    } else if (!state.sessionId && messagesOf(state).length === 0) {
        content = state.projects.length > 0
            ? [element('h2', '', 'Hôm nay làm gì?'), element('p', '', 'Chọn dự án và trợ lý ở ô bên dưới rồi nhắn tin đầu tiên.')]
            : [element('h2', '', 'Chưa có dự án nào.'), element('p', '', 'Thêm dự án vào config.yaml ở AI Server rồi khởi động lại agent.')];
    }

    const key = content?.map((n) => n.textContent).join('|') ?? '';
    blank.hidden = !content;
    if (blank.dataset.key === key) return; // keep the focus on a button that is still there
    blank.dataset.key = key;
    blank.replaceChildren(...(content ?? []));
}

const drawn = new Map(); // commandId -> { key, node }

function renderMessages() {
    const list = $('messages');
    const messages = messagesOf(state);
    const ids = new Set(messages.map((m) => m.commandId));
    for (const [id, { node }] of drawn) {
        if (ids.has(id)) continue;
        node.remove();
        drawn.delete(id);
    }

    messages.forEach((message, index) => {
        const key = JSON.stringify(message);
        let entry = drawn.get(message.commandId);
        if (entry?.key !== key) {
            const node = renderMessage(message);
            entry?.node.replaceWith(node);
            entry = { key, node };
            drawn.set(message.commandId, entry);
        }
        if (list.children[index] !== entry.node) list.insertBefore(entry.node, list.children[index] ?? null);
    });
}

function renderMessage(message) {
    const node = element('article', 'exchange');
    if (message.text) node.append(element('div', 'question', message.text));

    const answer = element('div', 'answer');
    for (const part of message.parts) {
        if (part.kind === 'action') {
            answer.append(element('p', 'action', part.content));
        } else {
            const text = element('div', 'text');
            text.innerHTML = renderMarkdown(part.content); // filtered there
            answer.append(text);
        }
    }
    if (message.reply) answer.append(element('p', message.status === 'FAILED' ? 'problem' : 'plain', message.reply));
    if (answer.childElementCount > 0) node.append(answer);

    if (message.status === 'NOT_SENT') {
        const row = element('div', 'not-sent');
        row.append(element('p', '', ['Chưa gửi được.', message.error].filter(Boolean).join(' ')),
            button('Gửi lại', () => resend(message.commandId)),
            button('Xóa', () => update({ type: 'discard', commandId: message.commandId }), 'quiet'));
        node.append(row);
    } else if (STATUS_TEXT[message.status]) {
        node.append(element('p', `progress ${message.status.toLowerCase()}`, STATUS_TEXT[message.status]));
    }
    return node;
}

function renderApproval() {
    const approval = state.configured ? pendingApproval(state) : null;
    $('approval').hidden = !approval;
    if (!approval) return;
    if (approval.approvalId !== drawnApproval) {
        // A click or Enter meant for the request before this one must not answer it
        drawnApproval = approval.approvalId;
        isApprovalNew = true;
        setTimeout(() => {
            if (drawnApproval !== approval.approvalId) return;
            isApprovalNew = false;
            renderApproval();
            renderComposer();
        }, TIME_TO_READ);
        $('approval-detail').textContent = approval.detail;
        $('approval-detail').scrollTop = 0;
    }
    $('approval-status').textContent = approval.locked ? 'Đã gửi, chờ AI Server xử lý.' : approval.error;
    $('approval-status').className = approval.locked ? '' : 'problem';
    $('approve').disabled = approval.locked || isApprovalNew;
    $('deny').disabled = approval.locked || isApprovalNew;
}

function renderNotice() {
    const notice = $('notice');
    const session = currentSession();
    let content = null;

    if (!state.configured || !state.loaded) {
        content = null; // the middle of the page already says it
    } else if (['unauthorized', 'notConfigured'].includes(state.connection.state)) {
        content = [state.connection.message ?? 'Chưa kết nối AI Server.', button('Mở Cài đặt', openSettings)];
    } else if (state.connection.state === 'network') {
        content = [state.connection.message ?? 'Không kết nối được tới Google.', button('Thử lại', refresh)];
    } else if (state.sessionId && couldNotBeCreated()) {
        content = ['Không tạo được cuộc chat này. Hãy tạo cuộc chat mới.'];
    } else if (session && ['CLOSED', 'ERROR'].includes(session.status) && !isBusySending()) {
        content = [session.status === 'CLOSED' ? 'Cuộc chat đã đóng.' : 'Cuộc chat bị ngắt.', button('Mở lại', () => send('/resume'))];
    } else if (state.connection.state === 'hostOffline') {
        content = ['AI Server đang offline. Lệnh chờ quá 5 phút sẽ bị từ chối.'];
    }

    const key = content?.map((c) => (typeof c === 'string' ? c : c.textContent)).join('|') ?? '';
    notice.hidden = !content;
    if (notice.dataset.key === key) return;
    notice.dataset.key = key;
    notice.replaceChildren(...(content ?? []).map((c) => (typeof c === 'string' ? element('p', '', c) : c)));
}

const isBusySending = () => state.active.some((a) => a.sessionId === state.sessionId)
    || state.sending.some((s) => s.sessionId === state.sessionId && ['SENDING', 'PENDING'].includes(s.status));

function renderComposer() {
    const isUsable = state.configured !== false && (state.loaded || state.connection.state === null);
    $('composer').hidden = !isUsable;
    $('new-chat-options').hidden = state.sessionId !== '' || state.projects.length === 0;
    renderChatOptions();
    updateSuggestions();
    $('send').disabled = !canSend();
    $('stop').hidden = stopState(state) === 'none';
    $('stop').disabled = stopState(state) === 'stopping';
    $('stop-text').textContent = stopState(state) === 'stopping' ? 'Đang dừng...' : 'Dừng';

    const extra = $('input').value.trim().length - MAX_TEXT_LENGTH;
    $('overflow').textContent = extra > 0 ? `Tin dài quá ${extra.toLocaleString('vi')} ký tự`
        : hasApprovalChanged ? 'Yêu cầu chờ duyệt vừa thay đổi. Xem lại rồi gửi lần nữa.' : '';
}

function fitInput() {
    const input = $('input');
    const wasAtBottom = isAtBottom();
    input.style.height = 'auto';
    input.style.height = `${input.scrollHeight}px`;
    if (wasAtBottom) scrollToBottom();
    renderComposer();
}

function loadDraft() {
    $('input').value = store.loadDraft(state.sessionId);
    isListClosed = true; // only typing opens it
    typedFor = null;
    noteTypedCommand();
    fitInput();
}

// ── Scrolling ───────────────────────────────────────────────────────────────

const isAtBottom = () => $('scroller').scrollHeight - $('scroller').scrollTop - $('scroller').clientHeight < 40;
const scrollToBottom = () => { $('scroller').scrollTop = $('scroller').scrollHeight; };
const renderToBottom = () => { $('to-bottom').hidden = isAtBottom(); };

// ── Events ──────────────────────────────────────────────────────────────────

$('new-chat').addEventListener('click', () => open(''));
$('sessions').addEventListener('click', (event) => {
    const id = event.target.closest('.session')?.dataset.id;
    if (id) open(id);
});
$('project-filter').addEventListener('change', () => { store.saveChoice('filter', $('project-filter').value); renderSessions(); });
$('new-project').addEventListener('change', () => { store.saveChoice('project', $('new-project').value); renderComposer(); });
$('new-provider').addEventListener('change', () => store.saveChoice('provider', $('new-provider').value));
$('toggle-closed').addEventListener('click', () => { showsClosed = !showsClosed; renderSessions(); });
$('toggle-sidebar').addEventListener('click', () => document.body.classList.toggle('show-sidebar'));
$('scrim').addEventListener('click', () => document.body.classList.remove('show-sidebar'));
$('refresh').addEventListener('click', refresh);
$('delete-chat').addEventListener('click', () => askDelete(false));
$('delete-cancel').addEventListener('click', () => $('delete-dialog').close());
$('delete-confirm').addEventListener('click', confirmDelete);
$('to-bottom').addEventListener('click', scrollToBottom);
$('scroller').addEventListener('scroll', renderToBottom, { passive: true });
$('send').addEventListener('click', () => { submitInput(); $('input').focus(); });
$('approve').addEventListener('click', () => answer('/ok'));
$('deny').addEventListener('click', () => answer('/no'));
$('stop').addEventListener('click', stop);
$('input').addEventListener('input', () => { isListClosed = false; noteTypedCommand(); store.saveDraft(state.sessionId, $('input').value); fitInput(); });
$('input').addEventListener('keydown', (event) => {
    // While a Vietnamese or Japanese word is being composed, Enter only confirms the word
    if (event.isComposing || event.keyCode === 229) return;
    if (!event.shiftKey && useKeyInList(event.key)) {
        event.preventDefault();
    } else if (event.key === 'Enter' && !event.shiftKey) {
        event.preventDefault();
        if (!event.repeat) submitInput();
    }
});
$('input').addEventListener('blur', closeSuggestions);
$('suggestions').addEventListener('mousedown', (event) => event.preventDefault()); // keeps the focus in the input
$('suggestions').addEventListener('click', (event) => {
    const name = event.target.closest('.suggestion')?.dataset.name;
    if (name) pick(name);
});
$('model-save').addEventListener('click', saveModel);
$('model-name').addEventListener('keydown', (event) => {
    if (event.key === 'Enter' && !event.isComposing && event.keyCode !== 229) saveModel();
});
$('mode').addEventListener('change', saveMode);
document.addEventListener('keydown', (event) => {
    // An option has the focus while its list is open: Escape closes that list (or the question) first
    if (event.key === 'Escape' && !event.target.closest?.('option, dialog')) document.body.classList.remove('show-sidebar');
});
document.addEventListener('click', async (event) => {
    const link = event.target.closest?.('a[href]');
    if (link) {
        event.preventDefault();
        post({ type: 'openLink', url: link.href });
        return;
    }
    const copy = event.target.closest?.('button.copy');
    if (!copy) return;
    try {
        await navigator.clipboard.writeText(copy.closest('.code').querySelector('code').textContent);
        copy.textContent = 'Đã chép';
    } catch {
        copy.textContent = 'Không chép được';
    }
    setTimeout(() => { copy.textContent = 'Sao chép'; }, 1500);
});
window.addEventListener('resize', fitInput);

// ── Start ───────────────────────────────────────────────────────────────────

$('new-provider').value = store.loadChoice('provider') || 'claude';
state = reduce(state, { type: 'restore', sending: store.loadUnsent() });
loadDraft();
render();

if (new URLSearchParams(location.search).has('demo')) {
    const demo = await import('./demo.js'); // not part of the released app
    demo.start(receive);
} else {
    listen(receive);
    post({ type: 'ready' });
}
