// The commands that can be typed in the chat. Other commands come from the sample list on the AI server.

const SYSTEM_COMMANDS = [
    ['/status', 'Tình trạng cuộc chat'],
    ['/stop', 'Ngắt lượt đang chạy'],
    ['/resume', 'Mở lại cuộc chat đã đóng hoặc bị lỗi'],
    ['/end', 'Đóng cuộc chat'],
    ['/delete', 'Xóa hẳn cuộc chat'],
    ['/clear', 'Xóa ngữ cảnh, bắt đầu lại trong cuộc chat này'],
    ['/compact', 'Nén ngữ cảnh'],
    ['/context', 'Xem mức dùng ngữ cảnh'],
    ['/model', 'Xem hoặc đổi model'],
    ['/mode', 'Đổi chế độ'],
    ['/ok', 'Đồng ý yêu cầu đang chờ'],
    ['/no', 'Từ chối yêu cầu đang chờ'],
    ['/projects', 'Danh sách dự án được phép'],
    ['/help', 'Giải thích các lệnh'],
].map(([name, description]) => ({ name, description }));

// Least free first. The AI server refuses a mode above its own configuration.
const MODES = {
    claude: ['plan', 'dontAsk', 'default', 'acceptEdits'],
    codex: ['read-only', 'workspace-write'],
};

export const modesFor = (provider) => MODES[provider] ?? [];

/** Commands that start with the text, while only a name has been typed. */
export function suggest(text, samples, system = SYSTEM_COMMANDS) {
    if (!/^\/\S*$/.test(text)) return [];
    const start = text.toLowerCase();
    return [...system, ...samples].filter((c) => c.name.toLowerCase().startsWith(start));
}
