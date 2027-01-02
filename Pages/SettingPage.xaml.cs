using All_in_One_Messenger.Helper;
using All_in_One_Messenger.Models;
using All_in_One_Messenger.Services;
using All_in_One_Messenger.Services.RemoteAi;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Windows.Storage.Pickers;

namespace All_in_One_Messenger.Pages;

public sealed partial class SettingPage : Page
{
    public event EventHandler? OnServersReordered;
    public event EventHandler? OnRemoteAiChanged;
    // Custom server list — bound to ListView in XAML.
    public ObservableCollection<CustomServerInfo> CustomServers { get; } = [];

    private bool _isLoading;
    private readonly UpdateService _updateService = new();

    // 42 icons (6 × 7) from Segoe MDL2 Assets, prioritizing icons suitable for the chat server.
    private static readonly (string Label, string Glyph)[] _iconOptions =
    [
        // ── Nhắn tin ──────────────────────────────────
        ("Globe",           "\uE774"),   // Globe
        ("Chat",            "\uE8BD"),   // Chat bubble
        ("Message",         "\uE715"),   // Message
        ("Quick Note",      "\uE70B"),   // Quick Note
        ("MapPin",          "\uE707"),   // MapPin
        ("Airplane",        "\uE709"),   // Airplane
        ("Favorite",        "\uE728"),   // FavoriteList
        // ── Giao tiếp ─────────────────────────────────
        ("Slideshow",       "\uE786"),   // Slideshow
        ("Phone",           "\uE717"),   // Phone
        ("Video call",      "\uE714"),   // Video camera
        ("Education",       "\uE7BE"),   // Education
        ("Work",            "\uE821"),   // Work
        ("Book",            "\uE736"),   // ReadingMode
        ("Tinder",          "\uECAD"),   // Tinder
        // ── Cộng đồng ─────────────────────────────────
        ("Person",          "\uE77B"),   // Person
        ("System",          "\uE770"),   // System
        ("Bank",            "\uE825"),   // Bank
        ("Star",            "\uE734"),   // Star
        ("Report Document", "\uE9F9"),   // ReportDocument
        ("Monitor",         "\uE7F4"),   // Monitor
        ("OEM",             "\uE74C"),   // OEM
        // ── Giải trí ──────────────────────────────────
        ("Game",            "\uE7FC"),   // Game controller
        ("Camera",          "\uE722"),   // Camera
        ("Music",           "\uE8D6"),   // Music note — music bot servers
        ("Picture",         "\uE8B9"),   // Picture
        ("Cloud",           "\uE753"),   // Cloud
        ("Calendar",        "\uE8BF"),   // Calendar
        ("Processing",      "\uE9F5"),   // Processing
        // ── Công nghệ ─────────────────────────────────
        ("Connect",         "\uE703"),   // Connect
        ("Mobile Phone",    "\uE8EA"),   // Mobile phone
        ("Report Hacked",   "\uE730"),   // ReportHacked
        ("Magazine",        "\uE8A1"),   // PreviewLink
        ("Certificate",     "\uEB95"),   // Certificate
        ("Cloud Search",    "\uEDE4"),   // CloudSearch
        ("Gripper Tool",    "\uE75E"),   // GripperTool
        // ── Tiện ích ──────────────────────────────────
        ("Face",            "\uEB68"),   // NUIFace
        ("Health",          "\uE95E"),   // Health
        ("Color",           "\uE790"),   // Color
        ("Lock",            "\uE72E"),   // Lock
        ("Calendar",        "\uE787"),   // Calendar — event servers
        ("Task",            "\uE9D5"),   // Task
     ];

    public SettingPage()
    {
        InitializeComponent();

        Loaded += SettingPage_Loaded;
        // The page is created with the window: only count the files when somebody looks
        RegisterPropertyChangedCallback(VisibilityProperty, (_, _) => { if (Visibility == Visibility.Visible) ShowCacheSize(); });
    }

    /// <summary>
    /// Handling page load settings.
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private void SettingPage_Loaded(object sender, RoutedEventArgs e)
    {
        _isLoading = true;

        var mode = LoadNotificationMode();
        if (mode == NotificationService.NotificationModeSilent)
            RadioSilent.IsChecked = true;
        else
            RadioToast.IsChecked = true;

        var servers = AppSettings.GetCustomServers();
        if (DefaultServers.AddMissing(servers))
            AppSettings.SaveCustomServers(servers);

        CustomServers.Clear();
        foreach (var server in servers)
            CustomServers.Add(server);

        ShowNotificationNotice();
        LoadRemoteAiConnection();

        VersionText.Text = $"Phiên bản hiện tại: {GetCurrentVersion()}";
        _isLoading = false;
    }

    /// <summary>
    /// Notifications used to be on for every site. Tell people who update, until they close the notice.
    /// </summary>
    private void ShowNotificationNotice()
    {
        if (AppSettings.Get(AppConst.NotificationNoticeKey) is not null) return;

        if (AppSettings.HadSettingsAtStartup)
            NotificationNotice.IsOpen = true;
        else
            AppSettings.Set(AppConst.NotificationNoticeKey, "1");
    }

    private void NotificationNotice_Closed(InfoBar sender, InfoBarClosedEventArgs args)
        => AppSettings.Set(AppConst.NotificationNoticeKey, "1");

    /// <summary>
    /// Event: change mode notification.
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private void NotificationModeGroup_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isLoading) return;

        if (RadioSilent.IsChecked == true)
            SaveNotificationMode(NotificationService.NotificationModeSilent);
        else
            SaveNotificationMode(NotificationService.NotificationModeToast);
    }

    /// <summary>
    /// Event: Add custom server
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private async void AddServer_Click(object sender, RoutedEventArgs e)
    {
        var result = await ShowServerDialogAsync("Thêm chat server", "Thêm");
        if (result is null) return;

        var (name, url, iconName) = result.Value;

        var servers = AppSettings.GetCustomServers();
        var info = new CustomServerInfo { Name = name, Url = url, IconName = iconName, Order = servers.Count };

        servers.Add(info);
        AppSettings.SaveCustomServers(servers);

        DispatcherQueue.TryEnqueue(() =>
        {
            CustomServers.Add(info);
            App.MainWindow?.AddCustomServerTab(info);
        });
    }

    /// <summary>
    /// Event: Edit custom server
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private async void EditServer_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not string id) return;
        var server = CustomServers.FirstOrDefault(s => s.Id == id);
        if (server is null) return;

        var result = await ShowServerDialogAsync(
            "Chỉnh sửa server", "Lưu",
            server.Name, server.Url, server.IconType, server.IconName, isClaude: id == AppConst.TabClaude);
        if (result is null) return;

        var (name, url, iconName) = result.Value;

        // Update model — INPC automatically refreshes ListView
        server.Name = name;
        server.Url = url;
        server.IconName = iconName;

        // Persist
        var servers = AppSettings.GetCustomServers();
        var saved = servers.FirstOrDefault(s => s.Id == id);
        if (saved is not null)
        {
            saved.Name = name;
            saved.Url = url;
            saved.IconName = iconName;
        }
        AppSettings.SaveCustomServers(servers);

        DispatcherQueue.TryEnqueue(() =>
        {
            App.MainWindow?.UpdateCustomServerTab(id, server, url);
        });
    }

    /// <summary>
    /// Event: Show and hidden server
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private void HiddenServerToggle_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleButton btn || btn.Tag is not string id) return;
        if (btn is null) return;

        // Persist
        var servers = AppSettings.GetCustomServers();
        var saved = servers.FirstOrDefault(s => s.Id == id);

        if (btn.IsChecked == true && saved is not null) saved.IsEnabled = true;
        if (btn.IsChecked == false && saved is not null) saved.IsEnabled = false;

        AppSettings.SaveCustomServers(servers);
        OnServersReordered?.Invoke(this, EventArgs.Empty);
        ShowRemoteAiCard();
    }

    /// <summary>
    /// Event: Turn the notifications of a site on or off
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private void NotificationsToggle_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleButton btn || btn.Tag is not string id) return;

        var servers = AppSettings.GetCustomServers();
        var saved = servers.FirstOrDefault(s => s.Id == id);
        if (saved is null) return;

        saved.NotificationsEnabled = btn.IsChecked == true;
        AppSettings.SaveCustomServers(servers);
        App.MainWindow?.ApplyServerSettings(servers);
    }

    /// <summary>
    /// Event: Delete custom server
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private async void DeleteServer_Click(object sender, RoutedEventArgs e)
    {
        var result = await AppDialog.ShowConfirmAsync(XamlRoot, "Xóa", "Bạn có chắc muốn xóa?");
        if (!result) return;
        if (sender is not Button btn || btn.Tag is not string id) return;

        var server = CustomServers.FirstOrDefault(s => s.Id == id);
        if (server is null) return;

        if (server.IconType == IconType.Image)
            AppSettings.DeleteIconIfLocal(server.IconName);

        CustomServers.Remove(server);

        var servers = AppSettings.GetCustomServers();
        servers.RemoveAll(s => s.Id == id);
        for (int i = 0; i < servers.Count; i++) servers[i].Order = i;
        AppSettings.SaveCustomServers(servers);

        DispatcherQueue.TryEnqueue(() =>
        {
            App.MainWindow?.RemoveCustomServerTab(id);
        });
    }

    private async void ShowCacheSize()
    {
        if (CacheRing.IsActive || App.MainWindow is not { } window) return; // counting or clearing already

        SetCacheBusy(true);
        CacheText.Text = "Đang tính dung lượng...";
        try { CacheText.Text = $"Đang dùng {WebViewCache.Describe(await window.GetCacheSizeAsync())}."; }
        catch (Exception ex) { ShowCacheError(ex); }
        SetCacheBusy(false);
    }

    /// <summary>
    /// Event: Delete the cached files of all sites
    /// </summary>
    private async void ClearCache_Click(object sender, RoutedEventArgs e)
    {
        if (App.MainWindow is not { } window) return;

        SetCacheBusy(true);
        CacheText.Text = "Đang dọn...";
        try
        {
            long before = await window.GetCacheSizeAsync();
            await window.ClearCacheAsync();
            long after = await window.GetCacheSizeAsync();
            CacheText.Text = $"Đã dọn {WebViewCache.Describe(Math.Max(0, before - after))}, còn {WebViewCache.Describe(after)}.";
        }
        catch (Exception ex) { ShowCacheError(ex); }
        SetCacheBusy(false);
    }

    private void SetCacheBusy(bool busy)
    {
        CacheRing.IsActive = busy;
        ClearCacheButton.IsEnabled = !busy;
    }

    private void ShowCacheError(Exception ex)
    {
        AppLogger.Log($"[SettingPage] Cache error: {ex.Message}", ex);
        CacheText.Text = "Không đọc được thư mục cache.";
    }

    /// <summary>
    /// Event: Check update new version
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private async void CheckUpdate_Click(object sender, RoutedEventArgs e)
    {
        SetCheckUpdateLoading(true);
        CheckUpdate.IsEnabled = false;

        try
        {
            await Task.Delay(2000);
            var releaseResult = await _updateService.GetLatestReleaseAsync();
            SetCheckUpdateLoading(false);

            if (!releaseResult.Success || releaseResult.Data == null)
            {
                await AppDialog.ShowMessageAsync(this.XamlRoot, "Không thể kiểm tra cập nhật", releaseResult.ErrorMessage ?? "Lỗi không xác định.");
                return;
            }

            var releaseInfo = releaseResult.Data;
            var currentVersion = GetCurrentVersion();
            var latestVersion = NormalizeVersion(releaseInfo.TagName);

            if (string.IsNullOrEmpty(latestVersion))
            {
                await AppDialog.ShowMessageAsync(this.XamlRoot, "Không thể kiểm tra cập nhật", "Không tìm thấy thông tin phiên bản từ GitHub.");
                return;
            }

            if (!IsNewerVersion(currentVersion, latestVersion))
            {
                await AppDialog.ShowMessageAsync(this.XamlRoot, "Cập nhật", $"Phiên bản hiện tại ({currentVersion}) đã là mới nhất.");
                return;
            }

            var asset = PickInstallerAsset(releaseInfo.Assets);

            var dialog = new ContentDialog
            {
                Title = "Có phiên bản mới",
                Content = $"Phiên bản hiện tại: {currentVersion}\nPhiên bản mới: {latestVersion}\n\nBạn có muốn tải về và cài đặt ngay không?",
                PrimaryButtonText = "Tải về và Cài đặt",
                SecondaryButtonText = "Mở trang GitHub",
                CloseButtonText = "Để sau",
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = CheckUpdate.XamlRoot,
                RequestedTheme = ActualTheme
            };

            var dialogResult = await dialog.ShowAsync();

            if (dialogResult == ContentDialogResult.Primary)
            {
                if (asset == null || string.IsNullOrEmpty(asset.DownloadUrl))
                {
                    await Windows.System.Launcher.LaunchUriAsync(new Uri(releaseInfo.HtmlUrl));
                    return;
                }

                var tempPath = Path.Combine(Path.GetTempPath(), asset.Name);
                var progressDowload = AppDialog.CreateProgressDialog(this.XamlRoot, "Đang tải về", $"Đang tải {asset.Name}...");
                progressDowload.Show();
                ServiceResult<string> downloadResult;
                try
                {
                    var progress = new Progress<double>(percent =>
                        progressDowload.UpdateProgress(percent, $"Đang tải {asset.Name}... ({percent:0}%)"));

                    downloadResult = await _updateService.DownloadFileAsync(asset.DownloadUrl, tempPath, progress);
                }
                finally
                {
                    progressDowload.Close();
                }

                if (!downloadResult.Success || downloadResult.Data == null)
                {
                    await AppDialog.ShowMessageAsync(this.XamlRoot, "Lỗi tải về", downloadResult.ErrorMessage ?? "Lỗi không xác định.");
                    return;
                }

                if (!RunInstaller(downloadResult.Data, out var runError))
                {
                    await AppDialog.ShowMessageAsync(this.XamlRoot, "Lỗi cài đặt", runError ?? "Không thể chạy file cài đặt.");
                    return;
                }

                await Task.Delay(300);
                Application.Current.Exit();
            }
            else if (dialogResult == ContentDialogResult.Secondary)
            {
                await Windows.System.Launcher.LaunchUriAsync(new Uri(releaseInfo.HtmlUrl));
            }
        }
        catch (Exception ex)
        {
            AppLogger.Log($"[SettingPage] CheckUpdate_Click error: {ex.Message}", ex);
        }
        finally
        {
            CheckUpdate.IsEnabled = true;
            SetCheckUpdateLoading(false);
        }
    }

    /// <summary>
    /// Event: Displaying the server dialog
    /// </summary>
    /// <returns></returns>
    private Task<(string Name, string Url, string IconName)?> ShowServerDialogAsync(
        string title, string primaryButton, string initName = "", string initUrl = "", IconType iconType = IconType.Glyph, string initIconName = "", bool isClaude = false)
    {
        if (string.IsNullOrEmpty(initIconName))
            initIconName = _iconOptions[0].Glyph;

        var nameBox = new TextBox
        {
            Header = "Tên hiển thị",
            PlaceholderText = "e.g. Discord",
            Text = initName
        };
        var urlBox = new TextBox
        {
            Header = "URL",
            PlaceholderText = "e.g. https://discord.com/app",
            Text = initUrl,
            Visibility = isClaude ? Visibility.Collapsed : Visibility.Visible
        };
        var errorText = new TextBlock
        {
            Foreground = (Brush)Application.Current.Resources["SystemFillColorCriticalBrush"],
            FontSize = 12,
            Visibility = Visibility.Collapsed
        };

        string selectedIconName = initIconName;
        var pendingImages = new List<string>();

        var iconPicker = BuildIconPicker(iconType, selectedIconName, g =>
        {
            selectedIconName = g;
            if (!IsGlyphIcon(g) && !pendingImages.Contains(g)) pendingImages.Add(g);
        });

        var panel = new StackPanel { Spacing = 12, Width = 360 };
        panel.Children.Add(nameBox);
        panel.Children.Add(urlBox);
        panel.Children.Add(new TextBlock
        {
            Text = "Chọn icon",
            FontSize = 13,
            Margin = new Thickness(0, 4, 0, 0)
        });
        panel.Children.Add(iconPicker);
        panel.Children.Add(errorText);

        var dialog = new ContentDialog
        {
            Title = title,
            Content = new ScrollViewer
            {
                Content = panel,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                MaxHeight = 520
            },
            PrimaryButtonText = primaryButton,
            SecondaryButtonText = isClaude ? "Trả về mặc định" : string.Empty,
            CloseButtonText = "Hủy",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot,
            RequestedTheme = ActualTheme
        };

        // Validate in real-time as user types — hide errors when editing begins
        nameBox.TextChanged += (_, _) => errorText.Visibility = Visibility.Collapsed;
        urlBox.TextChanged += (_, _) => errorText.Visibility = Visibility.Collapsed;

        // Returns the result after the dialog closes
        var tcs = new TaskCompletionSource<(string, string, string)?>();

        void DeleteUnusedIcons(string chosenIcon)
        {
            foreach (var path in pendingImages)
                if (!string.Equals(path, chosenIcon, StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(path, initIconName, StringComparison.OrdinalIgnoreCase))
                    AppSettings.DeleteIconIfLocal(path);

            if (!string.Equals(initIconName, chosenIcon, StringComparison.OrdinalIgnoreCase))
                AppSettings.DeleteIconIfLocal(initIconName);
        }

        // Block closing the dialog if validation fails
        dialog.PrimaryButtonClick += (d, args) =>
        {
            var name = nameBox.Text.Trim();
            var url = urlBox.Text.Trim();

            if (string.IsNullOrEmpty(name) || (string.IsNullOrEmpty(url) && !isClaude))
            {
                errorText.Text = isClaude ? "Vui lòng điền tên." : "Vui lòng điền đầy đủ tên và URL.";
                errorText.Visibility = Visibility.Visible;
                args.Cancel = true;
                return;
            }

            if (!isClaude && !url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                url = "https://" + url;

            if (!isClaude && !Uri.TryCreate(url, UriKind.Absolute, out _))
            {
                errorText.Text = "URL không hợp lệ.";
                errorText.Visibility = Visibility.Visible;
                args.Cancel = true;
                return;
            }

            DeleteUnusedIcons(selectedIconName);
            tcs.TrySetResult((name, url, selectedIconName));
        };

        dialog.SecondaryButtonClick += (_, _) =>
        {
            DeleteUnusedIcons(AppConst.DefaultClaudeIcon);
            tcs.TrySetResult((AppConst.AppIdClaude, initUrl, AppConst.DefaultClaudeIcon));
        };

        dialog.CloseButtonClick += (_, _) =>
        {
            foreach (var path in pendingImages)
                if (!string.Equals(path, initIconName, StringComparison.OrdinalIgnoreCase))
                    AppSettings.DeleteIconIfLocal(path);

            tcs.TrySetResult(null);
        };

        _ = dialog.ShowAsync();
        return tcs.Task;
    }

    #region Connection to the AI server
    private static readonly HttpClient _remoteAiHttp = RemoteAiClient.CreateHttp();

    private void LoadRemoteAiConnection()
    {
        RemoteAiUrlBox.Text = AppSettings.Get(RemoteAiSettings.UrlKey) ?? string.Empty;
        RemoteAiTokenBox.Password = RemoteAiSettings.Unprotect(AppSettings.Get(RemoteAiSettings.TokenKey)) ?? string.Empty;
        ShowRemoteAiCard();
    }

    private void ShowRemoteAiCard() => RemoteAiCard.Visibility =
        CustomServers.Any(s => s.Id == AppConst.TabClaude && s.IsEnabled) ? Visibility.Visible : Visibility.Collapsed;

    private void RemoteAiBox_LostFocus(object sender, RoutedEventArgs e) => SaveRemoteAiConnection();

    private void SaveRemoteAiConnection()
    {
        string url = RemoteAiUrlBox.Text.Trim();
        string token = RemoteAiTokenBox.Password.Trim();
        bool urlChanged = url != (AppSettings.Get(RemoteAiSettings.UrlKey) ?? string.Empty);
        bool tokenChanged = token != (RemoteAiSettings.Unprotect(AppSettings.Get(RemoteAiSettings.TokenKey)) ?? string.Empty);

        if (urlChanged) AppSettings.Set(RemoteAiSettings.UrlKey, url);
        if (tokenChanged) AppSettings.Set(RemoteAiSettings.TokenKey, token.Length == 0 ? string.Empty : RemoteAiSettings.Protect(token));
        if (urlChanged || tokenChanged) OnRemoteAiChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Event: Save the link and the token, then try them
    /// </summary>
    private async void RemoteAiCheck_Click(object sender, RoutedEventArgs e)
    {
        SaveRemoteAiConnection();
        RemoteAiCheckButton.IsEnabled = false;
        RemoteAiStatus.IsOpen = false;
        RemoteAiRing.IsActive = true;

        try
        {
            var status = await ConnectionCheck.RunAsync(_remoteAiHttp, RemoteAiUrlBox.Text, RemoteAiTokenBox.Password, CancellationToken.None);
            RemoteAiStatus.Message = status.Text;
            RemoteAiStatus.Severity = status.Level switch
            {
                ConnectionLevel.Good => InfoBarSeverity.Success,
                ConnectionLevel.Warning => InfoBarSeverity.Warning,
                _ => InfoBarSeverity.Error
            };
            RemoteAiStatus.IsOpen = true;
        }
        catch (Exception ex)
        {
            AppLogger.Log($"[SettingPage] RemoteAiCheck_Click error: {ex.Message}", ex);
        }
        finally
        {
            RemoteAiRing.IsActive = false;
            RemoteAiCheckButton.IsEnabled = true;
        }
    }
    #endregion

    /// <summary>
    /// Handle drag-and-drop server events on a list of custom servers.
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="args"></param>
    private void ServerListView_DragItemsCompleted(ListViewBase sender, DragItemsCompletedEventArgs args)
    {
        // Update the Order to its current position in the ObservableCollection
        for (int i = 0; i < CustomServers.Count; i++)
            CustomServers[i].Order = i;

        AppSettings.SaveCustomServers([.. CustomServers]);
        OnServersReordered?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Get the current version of the app.
    /// </summary>
    /// <returns></returns>
    private static string GetCurrentVersion()
    {
        var version = Assembly.GetExecutingAssembly()
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        return version?.Split('+')[0] ?? "0.0.0";
    }

    private static string NormalizeVersion(string tag)
    {
        if (string.IsNullOrWhiteSpace(tag)) return string.Empty;
        var v = tag.Trim();
        if (v.StartsWith("v", StringComparison.OrdinalIgnoreCase)) v = v[1..];
        var dashIdx = v.IndexOf('-');
        if (dashIdx >= 0) v = v[..dashIdx];
        return v;
    }

    private static bool IsNewerVersion(string current, string latest)
    {
        if (TryParseVersion(current, out var curV) && TryParseVersion(latest, out var latV))
            return latV! > curV!;

        return !string.Equals(current, latest, StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryParseVersion(string s, out Version? v)
    {
        v = null;
        if (string.IsNullOrWhiteSpace(s)) return false;
        if (!s.Contains('.')) s += ".0";
        return Version.TryParse(s, out v);
    }

    private static GitHubReleaseAsset? PickInstallerAsset(List<GitHubReleaseAsset> assets)
    {
        var preferred = assets.FirstOrDefault(a =>
            a.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
            a.Name.EndsWith(".msix", StringComparison.OrdinalIgnoreCase) ||
            a.Name.EndsWith(".msi", StringComparison.OrdinalIgnoreCase));

        return preferred ?? assets.FirstOrDefault();
    }

    private static bool RunInstaller(string filePath, out string? errorMessage)
    {
        errorMessage = null;
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = filePath,
                UseShellExecute = true,
                Arguments = "/CLOSEAPPLICATIONS /RESTARTAPPLICATIONS"
            });
            return true;
        }
        catch (Exception ex)
        {
            errorMessage = $"Không thể chạy file cài đặt: {ex.Message}";
            return false;
        }
    }

    private static string LoadNotificationMode() => AppSettings.Get(NotificationService.NotificationModeKey) ?? NotificationService.NotificationModeToast;

    private static void SaveNotificationMode(string mode) => AppSettings.Set(NotificationService.NotificationModeKey, mode);

    private void SetCheckUpdateLoading(bool isLoading)
    {
        CheckUpdate.IsEnabled = !isLoading;

        LoadingOverlay.Visibility = isLoading ? Visibility.Visible : Visibility.Collapsed;
        CheckUpdateRing.IsActive = isLoading;
    }

    private static Grid BuildIconPicker(IconType iconType, string initialIconName, Action<string> onChanged)
    {
        const int cols = 7;
        var toggles = new Dictionary<string, ToggleButton>(_iconOptions.Length + 1);
        bool updating = false;

        string currentIconName = initialIconName;

        var grid = new Grid { RowSpacing = 4, ColumnSpacing = 4 };
        for (int c = 0; c < cols; c++)
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });

        // ── 42 glyph icons ──────────────────────────────────────
        for (int i = 0; i < _iconOptions.Length; i++)
        {
            int row = i / cols;
            int col = i % cols;
            if (col == 0)
                grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(48) });

            var (label, glyph) = _iconOptions[i];
            var g = glyph;

            var tb = new ToggleButton
            {
                Width = 44,
                Height = 44,
                Padding = new Thickness(0),
                CornerRadius = new CornerRadius(8),
                IsChecked = g == initialIconName
            };
            ToolTipService.SetToolTip(tb, label);
            tb.Content = new FontIcon
            {
                Glyph = g,
                FontFamily = new FontFamily("Segoe MDL2 Assets"),
                FontSize = 18
            };
            tb.Checked += (_, _) =>
            {
                if (updating) return;
                updating = true;
                foreach (var (k, v) in toggles)
                    if (k != g) v.IsChecked = false;
                updating = false;

                currentIconName = g;
                onChanged(g);
            };
            toggles[g] = tb;
            Grid.SetRow(tb, row);
            Grid.SetColumn(tb, col);
            grid.Children.Add(tb);
        }

        // ── Last slot: select image from device ─────────────────
        {
            const string fileKey = "__file__";
            int idx = _iconOptions.Length;
            int row = idx / cols;
            int col = idx % cols;
            if (col == 0)
                grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(48) });

            bool initIsImage = iconType == IconType.Image;

            var thumb = new Image
            {
                Width = 28,
                Height = 28,
                Stretch = Stretch.UniformToFill,
                Visibility = initIsImage ? Visibility.Visible : Visibility.Collapsed
            };
            var addIcon = new FontIcon
            {
                Glyph = "\uEB9F",
                FontFamily = new FontFamily("Segoe MDL2 Assets"),
                FontSize = 18,
                Visibility = initIsImage ? Visibility.Collapsed : Visibility.Visible
            };

            string initialPath = ServerIcon.ResolvePath(initialIconName);
            if (initIsImage && File.Exists(initialPath))
                thumb.Source = new BitmapImage(new Uri(initialPath, UriKind.Absolute));
            else if (initIsImage)
            {
                thumb.Visibility = Visibility.Collapsed;
                addIcon.Visibility = Visibility.Visible;
                initIsImage = false;
                currentIconName = _iconOptions[0].Glyph;
            }

            var iconHost = new Grid();
            iconHost.Children.Add(addIcon);
            iconHost.Children.Add(thumb);

            var fileBtn = new ToggleButton
            {
                Width = 44,
                Height = 44,
                Padding = new Thickness(0),
                CornerRadius = new CornerRadius(8),
                Content = iconHost,
                IsChecked = initIsImage
            };
            ToolTipService.SetToolTip(fileBtn, "Chọn ảnh từ máy");

            fileBtn.Click += async (_, _) =>
            {
                if (updating) return;

                updating = true;
                foreach (var (k, v) in toggles)
                    if (k != fileKey) v.IsChecked = false;
                fileBtn.IsChecked = true;
                updating = false;

                var picker = new FileOpenPicker();
                var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow);
                WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);
                picker.FileTypeFilter.Add(".png");
                picker.FileTypeFilter.Add(".jpg");
                picker.FileTypeFilter.Add(".jpeg");
                picker.FileTypeFilter.Add(".webp");

                var file = await picker.PickSingleFileAsync();
                if (file == null)
                {
                    // Hủy → khôi phục trạng thái trước đó
                    updating = true;
                    fileBtn.IsChecked = !IsGlyphIcon(currentIconName);
                    if (IsGlyphIcon(currentIconName) && toggles.TryGetValue(currentIconName, out var prev))
                        prev.IsChecked = true;
                    updating = false;
                    return;
                }

                var savedPath = AppSettings.SaveIconLocally(file);

                if (string.IsNullOrEmpty(savedPath))
                {
                    updating = true;
                    fileBtn.IsChecked = false;
                    if (toggles.TryGetValue("\uE774", out var defBtn))
                        defBtn.IsChecked = true;
                    updating = false;

                    thumb.Source = null;
                    thumb.Visibility = Visibility.Collapsed;
                    addIcon.Visibility = Visibility.Visible;
                    ToolTipService.SetToolTip(fileBtn, "Chọn ảnh từ máy");

                    currentIconName = "\uE774";
                    onChanged("\uE774");
                    return;
                }

                thumb.Source = new BitmapImage(new Uri(savedPath, UriKind.Absolute));
                thumb.Visibility = Visibility.Visible;
                addIcon.Visibility = Visibility.Collapsed;
                ToolTipService.SetToolTip(fileBtn, file.Name);

                currentIconName = savedPath;
                onChanged(savedPath);
            };

            fileBtn.Unchecked += (_, _) =>
            {
                if (updating) return;
                thumb.Source = null;
                thumb.Visibility = Visibility.Collapsed;
                addIcon.Visibility = Visibility.Visible;
                ToolTipService.SetToolTip(fileBtn, "Chọn ảnh từ máy");
            };

            toggles[fileKey] = fileBtn;
            Grid.SetRow(fileBtn, row);
            Grid.SetColumn(fileBtn, col);
            grid.Children.Add(fileBtn);
        }

        return grid;
    }

    private static bool IsGlyphIcon(string value) => value.Length == 1 && value[0] >= '\uE700' && value[0] <= '\uF8FF';
}