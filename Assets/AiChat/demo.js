// Example data to look at the page without the AI server: index.html?demo=1&state=...
// Only part of Debug builds.

const now = new Date();
const ago = (minutes) => new Date(now - minutes * 60_000).toISOString();

const projects = [{ projectId: 'web', name: 'web-ban-hang' }, { projectId: 'agent', name: 'remote-ai-cli' },
    { projectId: 'long', name: 'he-thong-quan-ly-kho-van-va-giao-nhan-hang-hoa-noi-bo' }];
const sessions = [
    { sessionId: 'login', title: 'Sửa lỗi đăng nhập', provider: 'claude', projectId: 'web', status: 'RUNNING', mode: '', lastUsed: ago(1) },
    { sessionId: 'test', title: 'Viết test cho API đơn hàng, kiểm tra cả trường hợp hết hàng và hoàn tiền', provider: 'claude', projectId: 'web', status: 'PENDING_APPROVAL', mode: '', lastUsed: ago(12) },
    { sessionId: 'docs', title: 'Viết lại tài liệu cài đặt', provider: 'codex', projectId: 'agent', status: 'IDLE', mode: '', lastUsed: ago(90) },
    { sessionId: 'stock', title: 'Đối chiếu tồn kho', provider: 'claude', projectId: 'long', status: 'ERROR', mode: '', lastUsed: ago(3000) },
    { sessionId: 'old', title: 'Nâng cấp thư viện', provider: 'claude', projectId: 'agent', status: 'CLOSED', mode: '', lastUsed: ago(20_000) },
];

const commands = [
    { commandId: '1', text: 'Khách báo không đăng nhập được sau khi đổi mật khẩu. Xem giúp tôi lỗi ở đâu rồi sửa luôn nhé.', status: 'DONE', reply: '', ts: '' },
    { commandId: '2', text: 'Thêm test cho trường hợp này', status: 'DONE', reply: '', ts: '' },
    { commandId: '3', text: 'Chạy lại toàn bộ test', status: 'RUNNING', reply: '', ts: '' },
    { commandId: '4', text: '/ok', status: 'DONE', reply: '', ts: '' },
];
const outputs = [
    ['1', '▸ Đọc src/auth/token.py'], ['1', '▸ Tìm "check_token" trong src/'], ['1', '▸ Sửa src/auth/token.py'],
    ['1', `Lỗi nằm ở \`check_token\`: mã cũ vẫn được so với mật khẩu **trước khi đổi**, nên mọi lần đăng nhập sau đó đều bị từ chối.

\`\`\`python
def check_token(token: str, user: User) -> bool:
    # Mã được cấp trước lần đổi mật khẩu gần nhất thì không còn giá trị
    if token.issued_at < user.password_changed_at:
        return False
    return hmac.compare_digest(token.signature, sign(token.payload, key=settings.SECRET_KEY, algorithm="sha256"))
\`\`\`

Những gì đã đổi:

- Lưu thời điểm đổi mật khẩu vào cột \`password_changed_at\`.
- So thời điểm đó với lúc cấp mã, xem thêm [tài liệu](https://docs.python.org/3/library/hmac.html).

| Trường hợp | Trước | Sau |
|---|---|---|
| Vừa đổi mật khẩu | Bị từ chối | Đăng nhập được |
| Mã cũ bị lộ | Vẫn dùng được | Hết giá trị |`],
    ['2', '▸ Sửa tests/test_token.py'], ['2', '✗ pytest tests/test_token.py'], ['2', '▸ Sửa tests/test_token.py'], ['2', '▸ pytest tests/test_token.py'],
    ['2', 'Đã thêm 2 test, cả hai đều đạt.'],
    ['3', '▸ pytest'], ['4', 'Đã đồng ý'], ['3', 'Test đã chạy xong, đang đọc kết quả.', '4'],
].map(([commandId, content, after = commandId], i) => ({ eventId: `e${i}`, commandId, content, after }));

const manyCommands = Array.from({ length: 200 }, (_, i) => ({ commandId: `m${i}`, text: `Câu hỏi số ${i + 1}`, status: 'DONE', reply: '', ts: '' }));
const manyOutputs = manyCommands.map((c, i) => ({ eventId: `o${i}`, commandId: c.commandId, content: outputs[3].content }));

export function start(receive) {
    const which = new URLSearchParams(location.search).get('state') ?? 'chat';
    const sessionId = { chat: 'login', many: 'login', offline: 'docs', approval: 'test', error: 'stock', failed: 'docs' }[which] ?? '';
    if (which === 'loading') return receive({ type: 'config', name: 'Claude', configured: true });
    if (which === 'setup') return receive({ type: 'config', name: 'Claude', configured: false });

    localStorage.setItem('session', sessionId);
    receive({ type: 'config', name: 'Claude', configured: true });
    receive({
        type: 'view', sessionId, reset: true, data: {
            projects, sessions: which === 'empty' ? [] : sessions, samples: [{ name: '/review', description: 'Đọc lại thay đổi chưa commit và nêu lỗi' }, { name: '/dich', description: 'Dịch tài liệu sang tiếng Việt' }], active: [],
            approvals: [{ approvalId: 'q', sessionId: 'test', detail: 'Chạy lệnh: pytest tests/orders --maxfail=1' }],
            commands: which === 'many' ? manyCommands : sessionId ? commands.slice(0, which === 'chat' ? 4 : 2) : [],
            outputs: which === 'many' ? manyOutputs : sessionId ? outputs : [],
        },
    });
    const inHours = (hours) => ago(-60 * hours);
    receive({ type: 'limits', readAt: ago(2), windows: [{ label: '5 giờ', percent: 42, resetsAt: inHours(2) }, { label: 'Tuần', percent: 86, resetsAt: inHours(80) }] });
    receive({ type: 'connection', state: which === 'offline' ? 'hostOffline' : 'ok', lastContact: null, message: null });
    if (which === 'failed') {
        receive({ type: 'send', commandId: 'x', sessionId, newSession: null, approvalId: '', text: 'Kiểm tra lại các liên kết trong README' });
        receive({ type: 'sendResult', commandId: 'x', ok: false, sessionId, status: '', error: 'Không kết nối được tới Google.' });
    }
    document.getElementById('scroller').scrollTop = 1e9;
}
