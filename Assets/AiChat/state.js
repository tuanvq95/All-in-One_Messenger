// What the page knows, without any DOM. Messages come from the app (config, view,
// sendResult, connection) and from the page itself (open, send, resend, discard, restore).

// The agent cuts a long reply into pieces of this many characters (max_chunk_chars in remote-ai-cli).
const PIECE_LENGTH = 8000;

const BUSY_SESSIONS = new Set(['CREATING', 'RUNNING', 'PENDING_APPROVAL']);

export function initialState() {
    return {
        name: '',
        configured: null, // not known yet
        connection: { state: null, lastContact: null, message: null },
        limits: null, // { readAt, windows } of the Claude plan, once the AI server has told them
        loaded: false, // the lists below have been read once
        projects: [],
        sessions: [],
        samples: [],
        active: [],
        approvals: [],
        sessionId: '', // '' is the "new chat" screen
        isSessionLoaded: true, // the conversation below has been read
        newChatId: null, // the first message of the chat on that screen
        commands: [],
        outputs: [],
        sending: [], // messages the Web App has not shown us yet
        answers: {}, // approvalId -> { commandId, error } of the /ok or /no that was sent for it
    };
}

export function reduce(state, message) {
    switch (message.type) {
        case 'config':
            return { ...state, name: message.name, configured: message.configured, limits: null };
        case 'connection':
            return { ...state, connection: { state: message.state, lastContact: message.lastContact, message: message.message } };
        case 'limits':
            return { ...state, limits: { readAt: message.readAt, windows: message.windows } };
        case 'open':
            return openSession(state, message.sessionId);
        case 'view':
            return applyView(state, message);
        case 'send':
            return {
                ...state,
                answers: withAnswer(state, message),
                newChatId: message.newSession ? message.commandId : state.newChatId,
                sending: [...state.sending, {
                    commandId: message.commandId,
                    sessionId: message.sessionId,
                    newSession: message.newSession ?? null,
                    approvalId: message.approvalId ?? '',
                    text: message.text,
                    status: 'SENDING',
                    error: '',
                }],
            };
        case 'resend':
            return resend(state, message.commandId);
        case 'discard':
            return { ...state, sending: state.sending.filter((s) => s.commandId !== message.commandId) };
        case 'restore':
            return { ...state, sending: message.sending };
        case 'sendResult':
            return applySendResult(state, message);
        default:
            return state;
    }
}

function openSession(state, sessionId) {
    const unsent = sessionId === '' ? state.sending.findLast((s) => s.newSession && s.status === 'NOT_SENT') : null;
    return { ...state, sessionId, isSessionLoaded: sessionId === '', newChatId: unsent?.commandId ?? null, commands: [], outputs: [] };
}

const withAnswer = (state, { commandId, approvalId }) =>
    (approvalId ? { ...state.answers, [approvalId]: { commandId, error: '' } } : state.answers);

function resend(state, commandId) {
    const next = updateSending(state, commandId, { status: 'SENDING', error: '' });
    next.answers = withAnswer(state, state.sending.find((s) => s.commandId === commandId));
    const isNewChat = state.sessionId === '' && state.sending.some((s) => s.commandId === commandId && s.newSession);
    return isNewChat ? { ...next, newChatId: commandId } : next;
}

/** True when a message for this session ('' for new chats) could not be sent. */
export const hasUnsent = (state, sessionId) => state.sending.some((s) => s.status === 'NOT_SENT' && belongsTo(s, sessionId));

const belongsTo = (sent, sessionId) => (sessionId === '' ? sent.newSession !== null : sent.sessionId === sessionId);

function applyView(state, { sessionId, reset, data }) {
    const next = {
        ...state,
        loaded: true,
        projects: data.projects,
        sessions: data.sessions,
        samples: data.samples,
        active: data.active,
        approvals: data.approvals,
    };
    const isWaiting = new Set(data.approvals.map((a) => a.approvalId));
    next.answers = Object.fromEntries(Object.entries(state.answers).filter(([approvalId]) => isWaiting.has(approvalId)));
    for (const command of data.commands) {
        if (command.status === 'FAILED') next.answers = withFailedAnswer(next, command.commandId, command.reply);
    }
    if (sessionId !== state.sessionId) return next;

    next.isSessionLoaded = true;
    next.commands = merge(reset ? [] : state.commands, data.commands, 'commandId');
    next.outputs = merge(reset ? [] : state.outputs, data.outputs, 'eventId');
    const known = new Set(data.commands.map((c) => c.commandId));
    next.sending = state.sending.filter((s) => !known.has(s.commandId));
    return next;
}

/** Replace the items that are known already, add the others at the end. */
function merge(items, changes, key) {
    if (changes.length === 0) return items;
    const merged = new Map(items.map((item) => [item[key], item]));
    for (const change of changes) merged.set(change[key], change);
    return [...merged.values()];
}

/** The answer did not count: the request can be answered again. */
const withFailedAnswer = (state, commandId, error) => Object.fromEntries(Object.entries(state.answers).map(([approvalId, answer]) => (
    [approvalId, answer.commandId === commandId ? { commandId, error: error || 'AI Server không nhận câu trả lời.' } : answer])));

function applySendResult(state, { commandId, ok, sessionId, status, error }) {
    if (!ok || status === 'FAILED') state = { ...state, answers: withFailedAnswer(state, commandId, error) };
    if (!ok) return updateSending(state, commandId, { status: 'NOT_SENT', error });

    const next = updateSending(state, commandId, { status, error, sessionId, newSession: null });
    const isOpenNewChat = state.sessionId === '' && state.newChatId === commandId;
    return isOpenNewChat ? { ...next, sessionId, newChatId: null, commands: [], outputs: [] } : next;
}

function updateSending(state, commandId, changes) {
    return { ...state, sending: state.sending.map((s) => (s.commandId === commandId ? { ...s, ...changes } : s)) };
}

/** The Web App adds this command in front of the first message of a new chat. */
export const createsSession = (command) => command.commandId.endsWith('-new');

/** True while the session waits for the AI server. */
export function isBusy(state, sessionId = state.sessionId) {
    return state.active.some((a) => a.sessionId === sessionId)
        || state.sessions.some((s) => s.sessionId === sessionId && BUSY_SESSIONS.has(s.status));
}

const isUnfinished = (command) => !['DONE', 'FAILED', 'NOT_SENT'].includes(command.status);

/** True while a command of the open chat that matches is on its way or being handled. */
const hasUnfinished = (state, pattern) => state.commands.some((c) => pattern.test(c.text) && isUnfinished(c))
    || state.sending.some((s) => s.sessionId === state.sessionId && pattern.test(s.text) && isUnfinished(s));

/** The oldest request of the open chat that waits for an answer. */
export function pendingApproval(state) {
    const approval = state.approvals.find((a) => a.sessionId === state.sessionId);
    if (!approval) return null;
    const answer = state.answers[approval.approvalId];
    return {
        approvalId: approval.approvalId,
        detail: approval.detail,
        locked: answer ? answer.error === '' : hasUnfinished(state, /^\/(ok|no)(\s|$)/),
        error: answer?.error ?? '',
    };
}

/** Whether the open chat has a turn that can be stopped: none, possible or stopping. */
export function stopState(state) {
    const status = state.sessions.find((s) => s.sessionId === state.sessionId)?.status;
    const runs = ['RUNNING', 'PENDING_APPROVAL'].includes(status)
        || state.active.some((a) => a.sessionId === state.sessionId && a.status === 'RUNNING');
    if (!runs) return 'none';
    return hasUnfinished(state, /^\/stop$/) ? 'stopping' : 'possible';
}

/** True from the moment the open chat was told to go until it is gone, or the AI server refused. */
export const isDeleting = (state) => hasUnfinished(state, /^\/delete$/);

/** These are typed into a turn that goes on after them. */
const INTERRUPTS = /^\/(ok|no|stop)(\s|$)/;

/** The last of these commands between `command` and the one at `index`, or undefined. */
function interruptBefore(commands, index, command) {
    for (let i = index; i >= 0 && commands[i] !== command; i--) {
        if (INTERRUPTS.test(commands[i].text)) return commands[i];
    }
    return undefined;
}

/**
 * The conversation of the open session, oldest first. What a turn says after an answer
 * like /ok is a message of its own below that answer, without a question.
 */
export function messagesOf(state) {
    const indexOf = new Map(state.commands.map((c, index) => [c.commandId, index]));
    const partsOf = new Map();
    const restsOf = new Map(); // id of the answer -> Map(id of the turn -> parts)
    const restOf = (answer, commandId) => {
        if (!restsOf.has(answer.commandId)) restsOf.set(answer.commandId, new Map());
        const rests = restsOf.get(answer.commandId);
        if (!rests.has(commandId)) rests.set(commandId, []);
        return rests.get(commandId);
    };
    const endsAfter = new Map(); // id of the turn -> id of the last answer it goes on after
    for (const output of state.outputs) {
        const index = indexOf.get(output.after) ?? -1;
        const owner = indexOf.get(output.commandId) ?? Infinity;
        const answer = owner < index ? interruptBefore(state.commands, index, state.commands[owner]) : undefined;
        if (answer) {
            addPart(restOf(answer, output.commandId), output.content);
            endsAfter.set(output.commandId, answer.commandId);
            continue;
        }
        if (!partsOf.has(output.commandId)) partsOf.set(output.commandId, []);
        addPart(partsOf.get(output.commandId), output.content);
    }
    for (const [index, command] of state.commands.entries()) {
        if (command.status !== 'RUNNING' || INTERRUPTS.test(command.text)) continue;
        const answer = interruptBefore(state.commands.slice(index), state.commands.length - index - 1, command);
        if (!answer) continue;
        restOf(answer, command.commandId); // "running" belongs below the answer, even before there is more to show
        endsAfter.set(command.commandId, answer.commandId);
    }
    const plain = (parts) => parts.map(({ kind, content }) => ({ kind, content }));

    const messages = [];
    for (const command of state.commands) {
        const creates = createsSession(command);
        const parts = partsOf.get(command.commandId) ?? [];
        partsOf.delete(command.commandId);
        if (creates && command.status !== 'FAILED') continue;
        messages.push({
            commandId: command.commandId,
            text: creates ? 'Tạo cuộc chat' : command.text,
            ...(endsAfter.has(command.commandId) ? { status: 'DONE', reply: '' } : { status: command.status, reply: command.reply }),
            error: '',
            approvalId: '',
            parts: plain(parts),
        });
        for (const [commandId, rest] of restsOf.get(command.commandId) ?? []) {
            const turn = state.commands[indexOf.get(commandId)];
            const isEnd = endsAfter.get(commandId) === command.commandId;
            messages.push({
                commandId: `${commandId}+${command.commandId}`, // only to tell the messages apart
                text: '',
                status: isEnd ? turn.status : 'DONE',
                reply: isEnd ? turn.reply : '',
                error: '',
                approvalId: '',
                parts: plain(rest),
            });
        }
    }

    for (const sent of state.sending) {
        // Another new chat starts with an empty screen, but a message that failed must not get lost
        const isHere = belongsTo(sent, state.sessionId)
            && (state.sessionId !== '' || sent.commandId === state.newChatId || sent.status === 'NOT_SENT');
        if (!isHere || state.commands.some((c) => c.commandId === sent.commandId)) continue;
        const notSent = sent.status === 'NOT_SENT';
        messages.push({
            commandId: sent.commandId,
            text: sent.text,
            status: sent.status,
            reply: notSent ? '' : sent.error,
            error: notSent ? sent.error : '',
            approvalId: sent.approvalId,
            parts: [],
        });
    }

    const lost = [...partsOf.values()].flat().map(({ kind, content }) => ({ kind, content }));
    if (lost.length > 0) {
        messages.unshift({ commandId: '', text: '', status: 'DONE', reply: '', error: '', approvalId: '', parts: lost });
    }
    return messages;
}

function addPart(parts, content) {
    const isAction = /^[▸✗]/.test(content) && !content.includes('\n');
    const last = parts.at(-1);
    if (isAction) {
        parts.push({ kind: 'action', content });
    } else if (last?.kind === 'text') {
        last.content += (last.isCut ? '' : '\n\n') + content;
        last.isCut = isCutPiece(content);
    } else {
        parts.push({ kind: 'text', content, isCut: isCutPiece(content) });
    }
}

/** The agent counts characters, `length` counts an emoji twice. */
function isCutPiece(content) {
    return content.length >= PIECE_LENGTH && Array.from(content).length === PIECE_LENGTH;
}
