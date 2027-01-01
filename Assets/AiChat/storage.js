// What survives closing the page: the open chat, drafts, messages that did not get through.

const DRAFT = 'draft:';

export const loadSession = () => localStorage.getItem('session') ?? '';
export const saveSession = (sessionId) => localStorage.setItem('session', sessionId);

export const loadChoice = (name) => localStorage.getItem(`choice:${name}`) ?? '';
export const saveChoice = (name, value) => localStorage.setItem(`choice:${name}`, value);

export const loadDraft = (sessionId) => localStorage.getItem(DRAFT + sessionId) ?? '';
export function saveDraft(sessionId, text) {
    if (text) localStorage.setItem(DRAFT + sessionId, text);
    else localStorage.removeItem(DRAFT + sessionId);
}

export function saveUnsent(sending) {
    const unsent = sending.filter((s) => s.status === 'SENDING' || s.status === 'NOT_SENT');
    localStorage.setItem('unsent', JSON.stringify(unsent));
}

/** Messages that were on their way when the page closed may have arrived: sending them again is safe. */
export function loadUnsent() {
    try {
        const unsent = JSON.parse(localStorage.getItem('unsent') ?? '[]');
        return unsent.map((s) => (s.status === 'SENDING' ? { ...s, status: 'NOT_SENT', error: 'Chưa rõ tin đã tới nơi chưa. Gửi lại không làm lệnh chạy hai lần.' } : s));
    } catch {
        return [];
    }
}
