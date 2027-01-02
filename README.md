# All-in-One Messenger

Ứng dụng Windows tổng hợp nhiều nền tảng chat vào một cửa sổ duy nhất, xây dựng trên **WinUI 3** (Windows App SDK) và **WebView2**.

---

## Tính năng

- **Giao diện tích hợp**: Facebook Messenger, Zalo, Microsoft Teams nằm trên thanh điều hướng bên trái — chuyển tab tức thì, không cần mở nhiều trình duyệt.
- **Thêm server chat tuỳ chỉnh**: Hỗ trợ thêm bất kỳ trang web chat nào (Mattermost, Rocket.Chat, Discord, …) bằng cách nhập URL và chọn icon từ bộ Segoe MDL2 Assets hoặc ảnh tùy chỉnh.
- **Phiên đăng nhập độc lập**: Mỗi ứng dụng/server có profile WebView2 riêng (lưu tại `%LOCALAPPDATA%\AllinOneMessenger\Profiles\`) — đăng nhập một lần, lưu mãi, không ảnh hưởng lẫn nhau.
- **Tab Claude (mặc định ẩn)**: Chat với Claude Code và Codex chạy trên máy khác (gọi là AI Server), thông qua Web App của dự án remote-ai-cli. Xem [Tab Claude](#tab-claude).
- **Thông báo theo từng web**: Mỗi web có một nút chuông trong Cài đặt, mặc định tắt. Web nào bật chuông mới được chèn script thông báo.
- **Thông báo hệ thống**: Hook JavaScript `window.Notification` và `ServiceWorkerRegistration.showNotification` để chuyển thông báo từ trang web thành Windows Toast Notification.
- **Badge đếm tin nhắn**: Hiển thị số tin chưa đọc trên taskbar và icon tab điều hướng.
- **Chế độ tối / sáng**: Chuyển đổi ngay trên thanh tiêu đề, lưu tự động.
- **Mica backdrop**: Hiệu ứng trong suốt Mica của Windows 11.
- **Tự động lưu cài đặt**: Toàn bộ cài đặt (theme, chế độ thông báo, danh sách server tùy chỉnh) được lưu vào `%LOCALAPPDATA%\AllMessenger\settings.json`.
- **Khởi động nhanh**: Màn hình chờ hiện trong lúc các tab tải, tối đa 10 giây. Tab dùng gần nhất được tải trước, tab nào chưa xong thì tải tiếp ở chế độ nền.
- **Tiết kiệm RAM theo từng tab**: Trong Cài đặt, bật chuông để web nhận thông báo và luôn chạy nền. Chuông tắt (mặc định): không có thông báo, chỉ tải khi mở, sau đó ngủ khi bạn chuyển tab hoặc thu nhỏ cửa sổ quá 3 phút, và mở lại ngay khi bấm vào. Tab ngủ tự đóng sau 4 giờ không dùng, hoặc sớm hơn khi máy sắp hết bộ nhớ. Trang không ngủ được thì đóng sau 10 phút. Tab đã ẩn không được tải.
- **Dọn cache**: nút trong Cài đặt xóa file tạm của các web, không đăng xuất tài khoản.
- **Cập nhật phiên bản**: Màn hình setting có thể kiểm tra phiên bản mới nhất và chọn dowload về.

---

## Công nghệ sử dụng

| Thành phần   | Chi tiết                                  |
| ------------ | ----------------------------------------- |
| UI Framework | WinUI 3 — Windows App SDK 1.8             |
| Web Engine   | Microsoft WebView2 1.0.3179+              |
| Runtime      | .NET 8, x64                               |
| Packaging    | Unpackaged (không cần MSIX)               |
| Notification | Microsoft.Toolkit.Uwp.Notifications 7.1.3 |
| Installer    | Inno Setup                                |
| Ngôn ngữ     | C#                                        |

---

## Cấu trúc dự án

```
All_Messenger/
├── App.xaml / App.xaml.cs          # Điểm khởi động ứng dụng
├── MainWindow.xaml / .cs           # Cửa sổ chính, NavigationView, title bar, theme
│
├── Pages/
│   ├── MessengerPage.xaml/.cs      # Tab Facebook Messenger
│   ├── ZaloPage.xaml/.cs           # Tab Zalo
│   ├── TeamsPage.xaml/.cs          # Tab Microsoft Teams
│   ├── ClaudePage.cs               # Tab Claude (trang chat nằm trong Assets/AiChat)
│   ├── CustomServerPage.cs         # Tab server tuỳ chỉnh (tạo động, không có XAML)
│   └── SettingPage.xaml/.cs        # Trang cài đặt: thông báo + quản lý server
│
├── Helper/
│   ├── WebViewPageBase.cs          # Lớp cơ sở chung cho mọi tab WebView
│   ├── WebViewProfileHelper.cs     # Quản lý CoreWebView2Environment / profile độc lập
│   ├── WebViewNotificationHelper.cs# Inject JS hook bắt Notification API
│   ├── WebViewKeyEventBus.cs       # Tạo và bắt sự kiện khi người dùng nhấn phím tắt
│   ├── AppSettings.cs              # Lưu/đọc cài đặt từ settings.json
│   ├── AppLogger.cs                # Lưu thông tin log vào file error.log
│   ├── AppDialog.cs                # Tạo dialog popup common cho app
│
├── Services/
│   ├── RemoteAi/                   # Tab Claude: gọi Web App, lịch hỏi, thông báo
│   ├── UpdateService.cs            # Xử lý http client gọi tới API của git hub
│   └── NotificationService.cs      # Singleton: toast, taskbar badge, trạng thái session
│
├── Models/
│   ├── GitHubReleaseInfo.cs        # Model dùng cho xử lý dowload file từ github
│   └── CustomServerInfo.cs         # Model thông tin server tuỳ chỉnh
│
├── Assets/                         # Icon app, logo, icon Messenger/Zalo/Teams (light & dark)
└── installer/
    └── AllinOneMessenger_Setup.iss      # Script Inno Setup đóng gói cài đặt
```

---

## Yêu cầu hệ thống

- Windows 10 (1903 / build 18362) trở lên; Windows 11 khuyến nghị (Mica backdrop)
- Kiến trúc **x64**
- WebView2 Runtime (thường đã có sẵn trên Windows 11)

---

## Build & chạy

```powershell
# Debug
dotnet build -c Debug

# Release (self-contained, không cần cài .NET trên máy người dùng)
dotnet publish -c Release -r win-x64
```

Kết quả publish nằm tại `bin\Release\net8.0-windows10.0.19041.0\win-x64\publish\`.

Để đóng gói installer, mở `installer\AllinOneMessenger_Setup.iss` bằng **Inno Setup** và chọn **Build**.

---

## Thêm server chat tuỳ chỉnh

1. Mở **Settings** (biểu tượng bánh răng cuối thanh điều hướng).
2. Nhấn **Thêm server** → điền tên hiển thị, URL và chọn icon.
3. Server mới được lưu vào `settings.json` và xuất hiện ngay trên thanh điều hướng.
4. Mỗi server có profile WebView2 riêng — cookie, session, cache độc lập hoàn toàn.

---

## Tab Claude

Dùng khi bạn đã cài agent remote-ai-cli trên AI Server và triển khai Web App theo hướng dẫn của dự án đó. Tab này không bắt buộc: không dùng app thì vẫn điều khiển được từ Google Sheet.

1. Mở **Cài đặt**, bật hiển thị dòng **Claude** trong danh sách web. Nút sửa ở dòng này đổi được tên và logo.
2. Nhập link Web App (kết thúc bằng `/exec`) và mã `CLIENT_TOKEN` (trong **Project Settings → Script properties** của Apps Script), rồi nhấn **Kiểm tra kết nối**.
3. Mở tab Claude, chọn dự án và trợ lý, nhắn tin đầu tiên.

Trong cuộc chat:

- **Duyệt và dừng**: khi AI Server xin phép làm gì, thẻ duyệt hiện phía trên ô nhập với nút **Đồng ý** và **Từ chối**. Nút **Dừng** ngắt lượt đang chạy.
- **Xóa**: nút thùng rác ở đầu cuộc chat xóa cuộc chat và lịch sử của nó khỏi app, Google Sheet và AI Server, sau khi hỏi lại. File hội thoại do Claude hoặc Codex tự lưu trên AI Server vẫn còn. Cần bản Apps Script và agent có lệnh `/delete`.
- **Lệnh**: gõ `/` để chọn lệnh hệ thống hoặc lệnh mẫu. Nút **Model** và ô **Chế độ** đổi model và mức quyền trong giới hạn của AI Server.
- **Hạn mức Claude**: góc dưới danh sách cuộc chat hiện phần trăm đã dùng của hạn mức 5 giờ và tuần, giờ đặt lại và lúc đọc. AI Server đọc số này mỗi 5 phút mà không gửi prompt, app nhận kèm các lần cập nhật sẵn có, nên không tốn hạn mức. Cần bản agent và Web App có hỗ trợ.
- **Thông báo**: bật chuông ở dòng Claude để được báo khi có phản hồi mới hoặc cần duyệt. Thông báo không kèm nội dung chat. Trang vẫn ngủ khi không dùng vì app tự theo dõi.
- **Số lần gọi Google**: app hỏi Web App một lần khi mở tab, đổi cuộc chat, quay lại cửa sổ hoặc nhấn làm mới. Nếu bật chuông, app hỏi thêm một lần lúc khởi động. Ngoài ra app chỉ hỏi khi có lệnh đang chờ hoặc đang chạy.

---

## Lưu trữ dữ liệu

| Dữ liệu                         | Đường dẫn                                            |
| ------------------------------- | ---------------------------------------------------- |
| Cài đặt ứng dụng                | `%LOCALAPPDATA%\AllinOneMessenger\settings.json`     |
| Link và mã của tab Claude       | `settings.json` ở trên; mã được mã hóa theo tài khoản Windows (DPAPI) |
| Ghi lỗi                         | `%LOCALAPPDATA%\AllinOneMessenger\error.log`         |
| Icon cusom cho từng server      | `%LOCALAPPDATA%\AllinOneMessenger\ServerIcons\` |
| Profile WebView (cookie, cache) | `%LOCALAPPDATA%\AllinOneMessenger\Profiles\<AppId>\` |
