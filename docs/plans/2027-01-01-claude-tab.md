# Tab Claude và thông báo theo từng web — Kế hoạch triển khai (S10–S12)

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Điều khiển Claude Code và Codex trên AI Server từ một tab trong All-in-One, và chỉ chèn script thông báo vào web nào được bật.

**Tên gọi:** *AI Server* là máy chạy agent, Claude và Codex. *Client* trong kế hoạch này là All-in-One. Google Sheet vẫn là một Client dùng độc lập được, xem S13 trong kế hoạch đi kèm.

**Architecture:** Trang chat là HTML đóng gói trong app, chạy trong WebView2 và không có quyền gọi mạng. `RemoteAiService` (C#) giữ mã, gọi Apps Script, quyết định lúc nào cần hỏi và gửi dữ liệu cho trang. Logic thuần tách khỏi WinUI để test được.

**Tech Stack:** .NET 8, WinUI 3, WebView2, xUnit, JavaScript thuần (ES module), `node --test`, marked, DOMPurify, highlight.js.

**Spec:** `remote-ai-cli/.claude/.task/design-aio-chat.md`

**Kế hoạch đi kèm:** `remote-ai-cli/.claude/.task/sprints/PLAN_S9_S13.md`. Định dạng `submit`/`view` nằm ở Task 9.2 và 9.3 của kế hoạch đó.

## Global Constraints

- Nhánh `feature/claude-tab`. Code và commit bằng tiếng Anh, chữ hiển thị bằng tiếng Việt.
- Thông báo của mọi web **mặc định tắt**, kể cả Messenger, Zalo, Teams. Tab Claude **mặc định ẩn**.
- Tên ban đầu "Claude" và logo Claude; sửa được trong Cài đặt.
- Chuông tắt: không chèn script thông báo, tự đóng sau 10 phút không dùng. Chuông bật: chèn script, luôn chạy.
- Phím tắt Alt+số, Alt+F5 chạy ở cả hai trạng thái.
- Không có việc đang chờ thì Client không gửi request nào.
- Mã bí mật lưu bằng DPAPI, không ghi vào log, không gửi cho trang chat.
- Thông báo Windows không kèm nội dung tin.
- File của trang chat đặt trong `Assets\AiChat\`. Bản Release xoá mọi thư mục ngoài `en-US`, `vi`, `Assets` (target `RemoveUnusedLocales*` trong csproj).
- Không build đè lên `bin\Release` khi chỉ thử: bộ cài lấy file từ đó.

## Review Focus

1. Người dùng đổi tên tab Claude hoặc một web tự thêm thành "Zalo": tab không được lẫn vào Zalo thật (Task 10.4).
2. Trả lời của AI chứa HTML, script hoặc ảnh từ xa: hiện như chữ, không chạy, không tải (Task 11.2).
3. Đổi cuộc chat khi request cũ chưa về: câu trả lời không được hiện nhầm cuộc chat (Task 11.1).
4. Google trả trang HTML thay vì JSON (sai link, hết phiên triển khai): báo lỗi dễ hiểu, không crash (Task 10.3).
5. Bấm "Đồng ý" hai lần, hoặc yêu cầu hết hạn ngay lúc bấm: chỉ gửi một lần, hiện đúng kết quả (Task 12.1).

## Cấu trúc file

| File | Trách nhiệm |
|---|---|
| `Services/RemoteAi/RemoteAiModels.cs` | Kiểu dữ liệu của `submit`/`view` |
| `Services/RemoteAi/RemoteAiClient.cs` | HTTP, gửi lại, phân loại lỗi |
| `Services/RemoteAi/PollSchedule.cs` | Khi nào hỏi tiếp (hàm thuần) |
| `Services/RemoteAi/RemoteAiService.cs` | Trạng thái, vòng hỏi, thông báo |
| `Services/RemoteAi/RemoteAiSettings.cs` | Link và mã, mã hoá |
| `Pages/ClaudePage.cs` | Nối trang chat với `RemoteAiService` |
| `Assets/AiChat/` | `index.html`, `app.css`, `state.js`, `render.js`, `bridge.js`, `vendor/` |
| `Tests/` | `AllinOneMessenger.Tests.csproj`, `ai-chat/*.test.mjs` |

Bộ kiểm tra đầy đủ, gọi là **CHECK**:

```powershell
dotnet test Tests\AllinOneMessenger.Tests.csproj
node --test "Tests/ai-chat/*.test.mjs"
dotnet build AllinOneMessenger.csproj -c Debug -p:Platform=x64
```

---

# S10 — Cài đặt và nền của tab

**Exit:** bật/tắt thông báo từng web chạy đúng trên tài khoản thật; bật tab Claude và "Kiểm tra kết nối" báo thành công với Web App của S9.

### Task 10.1: Nút thông báo thay cho nút chạy nền

**Files:** Create `Tests/AllinOneMessenger.Tests.csproj`, `Tests/CustomServerInfoTests.cs`; Modify `AllinOneMessenger.csproj`, `AllinOneMessenger.sln`, `Models/CustomServerInfo.cs`, `Helper/WebViewPageBase.cs`, `MainWindow.xaml.cs`, `Pages/SettingPage.xaml`, `Pages/SettingPage.xaml.cs`

**Interfaces — Produces:**
- `CustomServerInfo.NotificationsEnabled : bool` (mặc định `false`), thay `KeepRunning`. `GetIconForNotifications(bool)` trả `\uEA8F` (bật) hoặc `\uE7ED` (tắt); `GetTooltipForNotifications(bool)`
- `WebViewPageBase.NotificationsEnabled : bool`, thay `KeepRunning`
- `MainWindow.ApplyServerSettings(IEnumerable<CustomServerInfo>)`, thay `ApplyRunModes`

Lưu ý: csproj chính tự gom mọi `*.cs`, nên phải loại `Tests\**` khỏi `Compile`, `Page`, `Content`, `None`, `EmbeddedResource`. Project test không tham chiếu app; nó link từng file nguồn thuần.

- [ ] **Step 1:** Tạo project test và viết test:

```csharp
[Fact] public void Notifications_are_off_by_default() => Assert.False(new CustomServerInfo().NotificationsEnabled);

[Fact] public void Settings_saved_by_older_versions_start_with_notifications_off()
{
    var s = JsonSerializer.Deserialize<CustomServerInfo>("""{"Id":"ZaloPage","Name":"Zalo","IsEnabled":true,"KeepRunning":true}""")!;
    Assert.False(s.NotificationsEnabled);
    Assert.True(s.IsEnabled);
}
```

`CustomServerInfo` đang dùng kiểu WinUI. Tách phần dữ liệu thành `partial` trong `Models/CustomServerInfo.cs` và phần hiển thị (`ImageSource`, `Visibility`) sang `Models/CustomServerInfo.View.cs`; project test chỉ link file đầu.

- [ ] **Step 2:** `dotnet test` → FAIL (chưa có thuộc tính). **Step 3:** Cài đặt; câu giải thích trong Cài đặt: `"Chuông bật: nhận thông báo và luôn chạy nền. Chuông tắt: chỉ tải khi mở, tự đóng sau 10 phút không dùng để tiết kiệm RAM."`
- [ ] **Step 4:** Thêm `InfoBar` ở đầu trang Cài đặt, hiện một lần (khoá `NotificationNoticeShown`) khi `settings.json` đã tồn tại từ trước: `"Thông báo hiện tắt cho mọi web. Bật chuông ở web bạn muốn nhận thông báo."`
- [ ] **Step 5:** **CHECK** đạt. Commit `feat: per-site notification switch, off by default`.

### Task 10.2: Chỉ chèn script thông báo khi được bật

**Files:** Create `Helper/WebViewShortcutHelper.cs`; Modify `Helper/WebViewNotificationHelper.cs`, `Helper/WebViewPageBase.cs`

**Interfaces — Produces:**
- `WebViewShortcutHelper.InjectAsync(CoreWebView2)`: phần "Hook 4", luôn chèn
- `WebViewNotificationHelper.InjectNotificationHookAsync(CoreWebView2)`: Hook 1–3, chỉ chèn khi `NotificationsEnabled`
- `WebViewNotificationHelper.ApplyPermissionsAsync(CoreWebView2, bool enabled)`
- `WebViewPageBase.ReloadWithSettings()`: `Unload()` rồi `LoadAsync()` nếu tab đang xem hoặc `NotificationsEnabled`

Khi tắt:
- `PermissionRequested` trả `Deny` cho `Notifications`, micro và camera vẫn `Allow`.
- Quyền đã cấp từ trước: duyệt `Profile.GetNonDefaultPermissionSettingsAsync()`, mục `Notifications` đang `Allow` thì đặt `Deny`. Khi bật lại, mục `Deny` thì đặt `Default`.
- `core.NotificationReceived += (_, e) => e.Handled = true` để chặn phần còn lại.

Sửa kèm: trong `getUnreadCount`, `group` là `null` ở mọi web không phải Mattermost nên số chưa đọc không bao giờ được gửi. Đổi thành `group ? group.querySelectorAll(...).length : 0`.

- [ ] **Step 1:** Test `Tests/ai-chat/hooks.test.mjs`: tách hai script ra file `Assets/Scripts/shortcuts.js`, `Assets/Scripts/notifications.js`, chạy trong `node:vm` với DOM giả:
  - `shortcuts.js`: Alt+3 gửi `{type:"shortcut",action:"switchTab",key:"3"}`; không đụng `window.Notification`.
  - `notifications.js`: `new Notification("a",{body:"b"})` gửi đúng một tin `notification`; tiêu đề `"(3) Chat"` gửi `{type:"badge",count:3}` cả khi trang không có `.SidebarChannelGroup`.
- [ ] **Step 2:** FAIL → cài đặt → **CHECK** đạt.
- [ ] **Step 3:** Thử thật với một web tự thêm trỏ tới trang có nút gọi `new Notification('thử')`. Kỳ vọng: tắt thì không có gì hiện; bật thì có; tắt lại thì hết; Alt+1 chạy ở cả hai.
- [ ] **Step 4:** Commit `feat: inject the notification script only when enabled`.

### Task 10.3: Cấu hình và kết nối Web App

**Files:** Create `Services/RemoteAi/RemoteAiSettings.cs`, `RemoteAiModels.cs`, `RemoteAiClient.cs`; Test `Tests/RemoteAiClientTests.cs`, `Tests/RemoteAiSettingsTests.cs`; Modify `AllinOneMessenger.csproj` (gói `System.Security.Cryptography.ProtectedData`)

**Interfaces — Produces:**

```csharp
static class RemoteAiSettings {
    static bool TryParseUrl(string? text, out Uri? url);   // https, host script.google.com, kết thúc /exec
    static string Protect(string token); static string? Unprotect(string stored); // DPAPI CurrentUser, base64; lỗi → null
}
enum RemoteAiError { Unauthorized, NotDeployed, Network, App }
class RemoteAiException(RemoteAiError kind, string message) : Exception
class RemoteAiClient(HttpClient http, Uri url, string token) {
    Task<ViewResult> ViewAsync(string sessionId, long since, CancellationToken ct);
    Task<SubmitResult> SubmitAsync(SubmitRequest request, CancellationToken ct);
}
```

`ViewResult`, `SubmitRequest`, `SubmitResult`: `record` theo đúng định dạng ở Task 9.2, 9.3. Khoá lưu: `RemoteAiUrl`, `RemoteAiToken`.

- [ ] **Step 1:** Viết test với `HttpMessageHandler` giả:

```csharp
Submit_retries_network_errors_with_the_same_command_id   // lỗi 2 lần rồi được → 3 request, cùng command_id
Submit_does_not_retry_app_errors                         // {"success":false,"error":"Tin quá dài..."} → 1 request, App
Html_answer_becomes_NotDeployed                          // 200 + "<!DOCTYPE html>" → NotDeployed
Unauthorized_is_reported                                 // {"success":false,"error":"unauthorized"}
Token_never_appears_in_exception_text
Url_must_be_an_exec_link                                 // http, host khác, /dev → false
Token_round_trips_and_garbage_returns_null
```

- [ ] **Step 2:** FAIL → cài đặt (timeout 30 giây, tối đa 3 lần, chờ 1 và 2 giây) → PASS.
- [ ] **Step 3:** **CHECK** đạt. Commit `feat: client for the remote-ai web app`.

### Task 10.4: Đưa tab Claude vào app

**Files:** Create `Pages/ClaudePage.cs`, `Assets/claude.png`, `Assets/AiChat/index.html`, `Helper/ServerIcon.cs`; Modify `Helper/AppConst.cs`, `Models/CustomServerInfo*.cs`, `MainWindow.xaml.cs`, `Pages/SettingPage.xaml(.cs)`, `Helper/WebViewPageBase.cs`, `AllinOneMessenger.csproj`; Test `Tests/ServerIconTests.cs`

**Interfaces — Produces:**
- `AppConst.TabClaude = "ClaudePage"`, `AppConst.AppIdClaude = "Claude"`, `AppConst.DefaultClaudeIcon = "builtin:claude"`
- `ServerIcon.ResolvePath(string iconName) : string`: `builtin:claude` → `<thư mục app>\Assets\claude.png`, còn lại giữ nguyên
- `WebViewPageBase`: `protected virtual void OnWebMessage(string raw)` (mặc định gọi `WebViewNotificationHelper`), `protected virtual bool UsesSiteScripts => true` (ClaudePage trả `false`, vẫn chèn phím tắt)
- `ClaudePage : WebViewPageBase`, `StartUri = https://ai-chat.example/index.html`, ánh xạ bằng `SetVirtualHostNameToFolderMapping("ai-chat.example", <app>\Assets\AiChat, Deny)` trong `OnCoreWebView2Ready`

- [ ] **Step 1:** `MainWindow` đang nhận ra tab mặc định bằng `server.Name`. Đổi sang `server.Id`, và `RebuildCustomNavItems` phải cập nhật tên, logo của dòng Claude. Test: `Default_servers_are_matched_by_id` cho hàm `CustomServerInfo.IsDefaultServer(string id)` (đổi thành `internal`), gồm ca tên `"Zalo"` nhưng id tự sinh → `false`.
- [ ] **Step 2:** Thêm dòng Claude vào `defaults` của `SettingPage_Loaded` với `IsEnabled = false`. Thêm `AppIdClaude` vào `exclude` của `CleanupUnusedProfiles`. Dòng Claude có nút sửa, không có nút xoá; hộp thoại sửa ẩn ô URL và có nút "Trả về mặc định".
- [ ] **Step 3:** Logo lấy từ bộ nhận diện chính thức của Anthropic. Không lấy được thì hỏi người dùng, không tự vẽ.
- [ ] **Step 4:** Thẻ "Kết nối AI Server" trong Cài đặt, chỉ hiện khi dòng Claude đang bật: ô link, `PasswordBox` cho mã, nút "Kiểm tra kết nối" gọi `ViewAsync("", 0)`. Thông báo theo loại lỗi:

| Kết quả | Chữ hiển thị |
|---|---|
| Thành công, AI Server liên lạc dưới 150 giây | Kết nối tốt. AI Server đang online. |
| Thành công, AI Server lâu không liên lạc | Kết nối tốt. AI Server đang offline. |
| `Unauthorized` | Sai mã. Lấy lại CLIENT_TOKEN trong Apps Script. |
| `NotDeployed` | Link không đúng hoặc Web App chưa được deploy. |
| `Network` | Không kết nối được tới Google. |

- [ ] **Step 5:** **CHECK** đạt. Build Release vào thư mục tạm (`-o <thư mục tạm>`), xác nhận còn `Assets\AiChat\index.html`.
- [ ] **Step 6:** Chạy app: mặc định không thấy tab; bật thì tab hiện trang trống; đổi tên và logo thì menu đổi ngay và còn nguyên sau khi mở lại.
- [ ] **Step 7:** Commit `feat: add the Claude tab and its connection settings`.

---

# S11 — Chat

**Exit:** từ tab Claude tạo được chat mới, gửi, đọc trả lời, đổi cuộc chat, tắt mở app vẫn thấy lại, trên AI Server thật.

### Task 11.1: Vòng hỏi và trạng thái

**Files:** Create `Services/RemoteAi/PollSchedule.cs`, `Services/RemoteAi/RemoteAiService.cs`; Test `Tests/PollScheduleTests.cs`, `Tests/RemoteAiServiceTests.cs`

**Interfaces — Produces:**

```csharp
record PollState(bool TabVisible, bool NotificationsEnabled, bool HasActiveWork, bool HostOnline, TimeSpan SinceLastChange, int Errors);
static class PollSchedule { static TimeSpan? NextDelay(PollState s); }   // null = không hỏi

class RemoteAiService {
    event Action<string>? MessageForPage;                 // JSON gửi cho trang
    event Action<RemoteAiNotice>? NoticeRaised;           // enum { ReplyReady, ApprovalNeeded }
    Task OpenSessionAsync(string sessionId);
    Task SendAsync(SubmitRequest request);
    Task RefreshAsync();
    void SetTabVisible(bool visible);
}
```

`NextDelay`, xét theo thứ tự: không có việc → `null`; không xem tab và tắt thông báo → `null`; có lỗi → `5 × 2^(Errors-1)` giây, tối đa 60; AI Server offline → 60; không xem tab → 15; 2 phút không đổi → 10; còn lại → 4.

`HasActiveWork`: `active` không rỗng, hoặc có session ở `CREATING`, `RUNNING`, `PENDING_APPROVAL`. Online: `server_time - last_contact` dưới 150 giây.

- [ ] **Step 1:** Test bảng cho `NextDelay`, mỗi quy tắc một dòng `[InlineData]`, thêm ca `Errors = 10` → 60. Test cho service với client và đồng hồ giả:

```csharp
Nothing_pending_sends_no_request_for_an_hour
Opening_the_tab_sends_exactly_one_request
Late_answer_for_the_previous_session_is_dropped
Switching_session_starts_from_since_zero
Only_one_request_is_in_flight
```

- [ ] **Step 2:** FAIL → cài đặt → **CHECK** đạt → commit `feat: poll only while something is pending`.

### Task 11.2: Trạng thái và hiển thị an toàn của trang chat

**Files:** Create `Assets/AiChat/state.js`, `render.js`, `vendor/*`, `vendor/LICENSES.md`; Test `Tests/ai-chat/state.test.mjs`, `render.test.mjs`

**Interfaces — Produces:**
- `reduce(state, message) → state`. Tin từ app: `{type:'config', name, configured}`, `{type:'view', sessionId, reset, data}`, `{type:'sendResult', commandId, ok, sessionId, status, error}`, `{type:'connection', state, lastContact}`, với `state` là `ok | hostOffline | network | unauthorized | notConfigured`
- `messagesOf(state) → [{commandId, text, status, reply, parts: [{kind: 'text'|'action', content}]}]`, cũ trước. Dòng bắt đầu bằng `▸` hoặc `✗` là `action`
- `renderMarkdown(text) → string` HTML đã lọc

- [ ] **Step 1:** Test `state`: ghép `outputs` đúng thứ tự và không nhân đôi khi nhận lại cùng `event_id`; tin đang gửi chuyển sang `PENDING` khi có `sendResult`, và gộp với dòng cùng `command_id` từ `view`; `reset` xoá hội thoại cũ.
- [ ] **Step 2:** Test `render`: `<script>alert(1)</script>`, `<img src=x onerror=...>`, `[x](javascript:alert(1))`, `![](https://a.test/p.png)` → kết quả không chứa `<script`, `onerror`, `javascript:`, `<img`. Khối code giữ nguyên ký tự `<`. Chạy DOMPurify trong test bằng `jsdom` (chỉ là gói dev, trong `Tests/ai-chat/package.json`).
- [ ] **Step 3:** FAIL → cài đặt. Thư viện chép vào `vendor/`, ghi phiên bản và giấy phép.
- [ ] **Step 4:** **CHECK** đạt → commit `feat: chat state and safe rendering`.

### Task 11.3: Giao diện chat

**Files:** Modify `Assets/AiChat/index.html`, `Pages/ClaudePage.cs`; Create `Assets/AiChat/app.css`, `bridge.js`, `app.js`

Trước khi viết: dùng skill thiết kế giao diện có sẵn (`impeccable`), lấy bố cục ở mục 5 của bản thiết kế làm đề bài.

**Interfaces:** Tin trang gửi cho app: `{type:'ready'}`, `{type:'open', sessionId}`, `{type:'send', commandId, sessionId, newSession, text, approvalId}`, `{type:'refresh'}`, `{type:'openSettings'}`, `{type:'openLink', url}`. Tin `shortcut` chuyển cho `WebViewNotificationHelper` như các tab khác.

- CSP trong `index.html`: `default-src 'none'; script-src 'self'; style-src 'self'; font-src 'self'; img-src 'self' data:; form-action 'none'; base-uri 'none'`
- `ClaudePage` chặn điều hướng ra khỏi `ai-chat.example`; cửa sổ mới chỉ mở link `http`/`https` bằng trình duyệt ngoài.
- `commandId` do trang sinh bằng `crypto.randomUUID()`; "Gửi lại" dùng lại đúng id cũ.
- Nháp lưu `localStorage` theo từng cuộc chat; cuộc chat mở gần nhất cũng lưu.
- Màu theo `prefers-color-scheme` (app đã đồng bộ sẵn qua `PreferredColorScheme`).
- `openLink` chỉ mở `http`/`https`.

- [ ] **Step 1:** Danh sách cuộc chat, lọc theo dự án, ẩn cuộc chat đã đóng (có nút hiện lại), màn hình "Cuộc chat mới".
- [ ] **Step 2:** Hội thoại, khối code có nút sao chép, tự cuộn xuống chỉ khi đang ở cuối.
- [ ] **Step 3:** Ô nhập: Enter gửi, Shift+Enter xuống dòng, **không gửi khi bộ gõ tiếng Việt đang ghép chữ** (`event.isComposing`). Chặn tin dài hơn 45.000 ký tự và hiện số ký tự thừa.
- [ ] **Step 4:** Các trạng thái, mỗi cái có chữ riêng:

| Trạng thái | Chữ hiển thị |
|---|---|
| Chưa cấu hình | Chưa kết nối AI Server. + nút "Mở Cài đặt" |
| Chưa có cuộc chat | Chưa có cuộc chat nào. Tạo cuộc chat đầu tiên. |
| Đang chờ AI Server | Chờ AI Server nhận (có thể tới 1 phút) |
| AI Server offline | AI Server đang offline. Lệnh chờ quá 5 phút sẽ bị từ chối. |
| Gửi lỗi | Chưa gửi được. + nút "Gửi lại" |
| Session lỗi hoặc đã đóng | nút "Mở lại" (gửi `/resume`) |

- [ ] **Step 5:** Mở trang bằng dữ liệu mẫu (`index.html?demo=1`, chỉ có trong Debug), chụp màn hình sáng và tối ở rộng 1100 và 700 px; kiểm tra tiếng Việt, tên dài, code dài, 200 tin.
- [ ] **Step 6:** **CHECK** đạt → commit `feat: chat interface`.

### Task 11.4: Chạy thật (cần bạn)

- [ ] Tạo chat mới, gửi 3 tin liên tiếp, đổi qua lại 2 cuộc chat khi một bên đang chạy, tắt mạng giữa chừng rồi bật lại, đóng app và mở lại. Không mất tin, không trùng tin, không lẫn cuộc chat.
- [ ] Để tab mở 30 phút không dùng, kiểm tra **Executions** của Apps Script: không có request nào từ Client.

---

# S12 — Điều khiển đủ

**Exit:** dùng một ngày làm việc không mở Google Sheet lần nào.

### Task 12.1: Duyệt và dừng

**Files:** Modify `Assets/AiChat/state.js`, `app.js`, `app.css`; Test `Tests/ai-chat/state.test.mjs`

**Interfaces:** `pendingApproval(state) → {approvalId, detail, locked} | null`, lấy yêu cầu cũ nhất của cuộc chat đang mở.

- [ ] **Step 1:** Test: bấm duyệt thì `locked = true` ngay, bấm lần hai không tạo tin gửi; `sendResult` lỗi thì mở khoá và hiện `"Yêu cầu đã hết hiệu lực"`; yêu cầu biến mất khỏi `approvals` thì thẻ đóng lại; cuộc chat khác đang chờ duyệt thì có dấu trong danh sách.
- [ ] **Step 2:** FAIL → cài đặt. Nút gửi `/ok` hoặc `/no <lý do>` kèm `approvalId`. Chi tiết yêu cầu hiện đầy đủ, không cắt. "Dừng" gửi `/stop`, chỉ hiện khi đang chạy.
- [ ] **Step 3:** **CHECK** đạt → commit `feat: approve, deny and stop from the chat`.

### Task 12.2: Lệnh `/`, model và chế độ

**Files:** Create `Assets/AiChat/commands.js`; Modify `app.js`; Test `Tests/ai-chat/commands.test.mjs`

**Interfaces:** `suggest(text, samples) → [{name, description}]`; `modesFor(provider) → string[]`: Claude `plan, dontAsk, default, acceptEdits`; Codex `read-only, workspace-write`.

- [ ] **Step 1:** Test: gõ `/` hiện lệnh hệ thống (trừ `/open`, `/new`) và lệnh mẫu; gõ `/re` lọc còn `/resume`, `/review`; có khoảng trắng sau tên lệnh thì đóng danh sách; văn bản thường chứa `/` ở giữa không mở danh sách.
- [ ] **Step 2:** FAIL → cài đặt. Nút Model mở ô nhập tên và gửi `/model <tên>`; không liệt kê sẵn tên model. Nút Chế độ gửi `/mode <tên>`, tắt khi đang chạy. Lỗi vượt mức do AI Server trả về, hiện nguyên văn.
- [ ] **Step 3:** **CHECK** đạt → commit `feat: slash commands, model and mode`.

### Task 12.3: Thông báo khi không xem tab

**Files:** Modify `Services/RemoteAi/RemoteAiService.cs`, `Services/NotificationService.cs`, `MainWindow.xaml.cs`; Test `Tests/RemoteAiServiceTests.cs`

- [ ] **Step 1:** Test:

```csharp
Reply_ready_is_raised_once_when_a_command_leaves_active
Approval_needed_is_raised_once_per_approval
No_notice_while_the_tab_is_visible_and_the_window_is_active
No_notice_and_no_polling_when_notifications_are_off
Page_unloaded_still_raises_notices
```

- [ ] **Step 2:** FAIL → cài đặt. Nội dung: `"<tên tab>: có phản hồi mới"`, `"<tên tab>: cần bạn duyệt"`. Bấm thông báo thì mở app và chuyển tới tab Claude. Số trên biểu tượng tab là số cuộc chat có tin mới hoặc chờ duyệt.
- [ ] **Step 3:** Tab Claude luôn tự đóng trang sau 10 phút kể cả khi bật chuông, vì `RemoteAiService` lo phần thông báo. Thêm `protected virtual bool KeepsPageLoaded => NotificationsEnabled` vào `WebViewPageBase`; `ClaudePage` trả `false`.
- [ ] **Step 4:** **CHECK** đạt → commit `feat: notices for the Claude tab`.

### Task 12.4: Chạy thật, tài liệu (cần bạn)

- [ ] Cập nhật `README.md`: tab Claude, thông báo theo từng web, nơi lưu link và mã.
- [ ] Chạy bảng nghiệm thu dưới đây với Claude; lặp lại với Codex nếu mạng AI Server cho phép.

---

# Nghiệm thu chung (S12, và lặp lại sau S13)

| # | Thao tác | Kỳ vọng |
|---|---|---|
| 1 | Tạo chat, gửi prompt, hỏi tiếp | Trả lời đúng ngữ cảnh |
| 2 | Yêu cầu tạo file, bấm Đồng ý | File được tạo ở AI Server |
| 3 | Yêu cầu chạy lệnh, bấm Từ chối | Lệnh không chạy, AI biết bị từ chối |
| 4 | Dừng giữa lượt rồi gửi tiếp | Lượt dừng, chat dùng tiếp được |
| 5 | Hai cuộc chat cùng chờ duyệt | Duyệt đúng cuộc chat, không lẫn |
| 6 | Tắt AI Server, gửi lệnh, bật lại sau 6 phút | Báo quá hạn, không chạy muộn |
| 7 | Khởi động lại agent giữa lượt | Báo bị ngắt, mở lại được |
| 8 | Lệnh mẫu `/review` | Nội dung được thay đúng |
| 9 | Đổi tên và logo tab | Menu và thông báo dùng tên mới |
| 10 | Ẩn tab Claude | Không còn request nào từ Client |
| 11 | Không dùng 30 phút | Không có request từ Client |
| 12 | Messenger, Zalo, Teams: tắt rồi bật chuông | Tắt không có thông báo; bật có, kể cả người gửi có ảnh đại diện |
