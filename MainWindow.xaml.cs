using All_in_One_Messenger.Helper;
using All_in_One_Messenger.Models;
using All_in_One_Messenger.Pages;
using All_in_One_Messenger.Services;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Media.Imaging;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Windows.ApplicationModel.DataTransfer;
using Windows.System;
using WinRT.Interop;

namespace All_in_One_Messenger;

/// <summary>
/// An empty window that can be used on its own or navigated to within a Frame.
/// </summary>
public sealed partial class MainWindow : Window
{
    private readonly AppWindow _appWindow;

    // ── Glyph ────────────────────────────────────────────────────────────────
    private const string GlyphDark = "\uF0CE";
    private const string Glyphlight = "\uEC8A";

    // ── Assets ───────────────────────────────────────────────────────────────
    private readonly BitmapImage _messengerLight;
    private readonly BitmapImage _messengerDark;
    private readonly BitmapImage _zaloLight;
    private readonly BitmapImage _zaloDark;
    private readonly BitmapImage _teamsLight;
    private readonly BitmapImage _teamsDark;

    private readonly Dictionary<string, (FrameworkElement Page, string AppId, NavigationViewItem MenuItem)> _tabs = null!;
    private readonly Dictionary<string, CustomServerPage> _customPages = [];

    private bool _isTabHeld = false;
    private string _activeTab = string.Empty;

    // ── Tab loading ──────────────────────────────────────────────────────────
    // The splash stays while the tabs load: 5s, plus 5s more if they are still loading
    private static readonly TimeSpan MaxStartupWait = TimeSpan.FromSeconds(5 + 5);
    private static readonly TimeSpan BackgroundLoadTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan MaxTimeMinimized = TimeSpan.FromMinutes(3);
    private DateTime? _minimizedAt;
    private readonly DispatcherTimer _idleTimer = new() { Interval = TimeSpan.FromMinutes(1) };

    public MainWindow()
    {
        InitializeComponent();

        // InitializeAssets
        _messengerLight = new(new Uri(AppConst.AssetMessengerLight));
        _messengerDark = new(new Uri(AppConst.AssetMessengerDark));
        _zaloLight = new(new Uri(AppConst.AssetZaloLight));
        _zaloDark = new(new Uri(AppConst.AssetZaloDark));
        _teamsLight = new(new Uri(AppConst.AssetTeamsLight));
        _teamsDark = new(new Uri(AppConst.AssetTeamsDark));

        // InitializeTabs
        _tabs = new()
        {
            [AppConst.TabZalo] = (ZaloPage, AppConst.AppIdZalo, ZaloTab),
            [AppConst.TabTeams] = (TeamsPage, AppConst.AppIdTeams, TeamsTab),
            [AppConst.TabMessenger] = (MessengerPage, AppConst.AppIdMessenger, MessengerTab),
            [AppConst.TabClaude] = (ClaudePage, AppConst.AppIdClaude, ClaudeTab),
            [AppConst.TabSettings] = (SettingPage, string.Empty, null!),
        };

        // Load saved custom servers
        var servers = AppSettings.GetCustomServers().OrderBy(s => s.Order).ToList();
        foreach (var server in servers)
        {
            if (CustomServerInfo.IsDefaultServer(server.Id))
            {
                var tab = _tabs[server.Id];
                if (server.Id == AppConst.TabClaude) SetNameAndIcon(tab.MenuItem, server);
                tab.MenuItem.Visibility = server.IsEnabled ? Visibility.Visible : Visibility.Collapsed;
                if (tab.Page is WebViewPageBase page)
                {
                    page.IsTabEnabled = server.IsEnabled;
                    page.NotificationsEnabled = server.NotificationsEnabled;
                }
                NavView.MenuItems.Remove(tab.MenuItem);
                NavView.MenuItems.Add(tab.MenuItem);
            }
            else
                AddCustomServerTab(server);
        }

        WebViewProfileHelper.CleanupUnusedProfiles(
            servers.Select(s => s.Id),
            exclude: [AppConst.AppIdTeams, AppConst.AppIdMessenger, AppConst.AppIdZalo, AppConst.AppIdClaude]
        );

        // InitializeWindow
        var hwnd = WindowNative.GetWindowHandle(this);
        _appWindow = AppWindow.GetFromWindowId(Win32Interop.GetWindowIdFromWindow(hwnd));
        _appWindow.SetIcon("Assets\\icon.ico");
        _appWindow.TitleBar.ExtendsContentIntoTitleBar = true;
        _appWindow.Resize(new Windows.Graphics.SizeInt32(1100, 720));
        SystemBackdrop = new MicaBackdrop();

        _appWindow.TitleBar.ButtonBackgroundColor = Colors.Transparent;
        _appWindow.TitleBar.ButtonInactiveBackgroundColor = Colors.Transparent;
        _appWindow.TitleBar.ButtonHoverBackgroundColor = Colors.Transparent;

        // InitializeTheme
        ApplyTheme(LoadTheme());
        UpdateIcons();

        // RegisterEvents
        ((FrameworkElement)Content).Loaded += OnWindowLoaded;
        Activated += (_, a) =>
        {
            bool isActive = a.WindowActivationState != WindowActivationState.Deactivated;
            NotificationService.Instance.SetWindowActive(isActive);
            ClaudePage.SetWindowActive(isActive);
        };
        VisibilityChanged += (_, a) =>
        {
            _minimizedAt = a.Visible ? null : DateTime.UtcNow;
            if (a.Visible) SetWindowAway(false);
            ClaudePage.SetWindowVisible(a.Visible);
        };

        NotificationService.Instance.TabBadgeChanged += OnTabBadgeChanged;
        NotificationService.Instance.TabRequested += appId =>
        {
            if (GetPage(appId)?.IsTabEnabled == true) NavigateToTab(appId);
        };

        // Register for KeyDown after the content is ready
        Content.KeyUp += Window_KeyUp;
        Content.KeyDown += Window_KeyDown;
        WebViewKeyEventBus.KeyComboReceived += OnShortcutFromWebView;

        NavView.Loaded += (_, _) => UpdateNavItemTooltips();
        SettingPage.OnServersReordered += (_, _) => RebuildCustomNavItems();
        SettingPage.OnRemoteAiChanged += (_, _) => ClaudePage.Reconnect();

        _idleTimer.Tick += (_, _) => ReleaseMemory();
        _idleTimer.Start();
    }

    /// <summary>
    /// Let the tabs that nobody uses sleep, and close those that were forgotten.
    /// </summary>
    private void ReleaseMemory()
    {
        if (DateTime.UtcNow - _minimizedAt >= MaxTimeMinimized) SetWindowAway(true);

        var idle = new List<IdleTab<WebViewPageBase>>();
        foreach (var page in GetPages())
        {
            page.ReloadIfPending();
            if (page.CheckIdle() is { } tab) idle.Add(tab);
        }

        foreach (var page in TabMemory.TabsToClose(idle, TabMemory.ReadLoad())) page.Unload();
    }

    private void SetWindowAway(bool away)
    {
        foreach (var page in GetPages()) page.SetWindowAway(away);
    }

    /// <summary>How much the cached files of all tabs take on disk.</summary>
    internal Task<long> GetCacheSizeAsync()
    {
        var paths = GetPages().Select(p => WebViewProfileHelper.GetPath(p.AppId)).ToList();
        return Task.Run(() => paths.Sum(WebViewCache.Size));
    }

    internal async Task ClearCacheAsync()
    {
        foreach (var page in GetPages()) await page.ClearCacheAsync();
    }

    #region Events window load page
    /// <summary>
    /// Open the last used tab and keep the splash while the tabs load, but never longer than MaxStartupWait.
    /// Tabs that are not ready by then continue loading in the background.
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private async void OnWindowLoaded(object sender, RoutedEventArgs e)
    {
        ((FrameworkElement)Content).Loaded -= OnWindowLoaded;

        string? lastTab = AppSettings.Get(AppConst.LastTabKey);
        var lastItem = NavView.MenuItems
            .OfType<NavigationViewItem>()
            .FirstOrDefault(i => i.Visibility == Visibility.Visible && i.Tag?.ToString() == lastTab);

        if (lastItem is not null)
            NavView.SelectedItem = lastItem;
        else
            WelcomeView.Visibility = Visibility.Visible;

        var loading = LoadBackgroundTabsAsync();
        await Task.WhenAny(loading, Task.Delay(MaxStartupWait));

        await HideSplashAsync();
        await loading;
    }

    /// <summary>
    /// Load the tabs that receive notifications one by one, so they do not compete for CPU, disk and RAM.
    /// </summary>
    private async Task LoadBackgroundTabsAsync()
    {
        // The tab the user is looking at goes first
        if (_tabs.TryGetValue(_activeTab, out var active) && active.Page is WebViewPageBase activePage)
            await Task.WhenAny(activePage.LoadAsync(), Task.Delay(BackgroundLoadTimeout));

        var tags = NavView.MenuItems.OfType<NavigationViewItem>().Select(i => i.Tag?.ToString() ?? string.Empty).ToList();
        foreach (var tag in tags)
        {
            // Check again each time: the user may have removed, hidden or changed the tab meanwhile
            if (!_tabs.TryGetValue(tag, out var entry) || entry.Page is not WebViewPageBase page) continue;
            if (!page.IsTabEnabled || !page.KeepsPageLoaded || page.WebView is not null) continue;

            await Task.WhenAny(page.LoadAsync(), Task.Delay(BackgroundLoadTimeout));
        }
    }

    /// <summary>
    /// Handling hidden splash screen.
    /// </summary>
    /// <returns></returns>
    private Task HideSplashAsync()
    {
        var tcs = new TaskCompletionSource();
        var fade = new DoubleAnimation
        {
            From = 1,
            To = 0,
            Duration = new Duration(TimeSpan.FromMilliseconds(250)),
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
        };
        var storyboard = new Storyboard();
        Storyboard.SetTarget(fade, SplashView);
        Storyboard.SetTargetProperty(fade, "Opacity");
        storyboard.Children.Add(fade);
        storyboard.Completed += (_, _) =>
        {
            SplashView.Visibility = Visibility.Collapsed;
            tcs.SetResult();
        };
        storyboard.Begin();
        return tcs.Task;
    }

    /// <summary>
    /// Update the tooltips for the items on the menu.
    /// </summary>
    private void UpdateNavItemTooltips()
    {
        var menuItems = NavView.MenuItems
            .OfType<NavigationViewItem>()
            .Where(i => i.Visibility == Visibility.Visible)
            .ToList();

        for (int i = 0; i < menuItems.Count; i++)
        {
            var item = menuItems[i];
            string name = item.Content?.ToString() ?? string.Empty;
            string shortcut = $"Alt + {i + 1}";
            ToolTipService.SetToolTip(item, $"{name}\n({shortcut})");
        }
    }

    /// <summary>
    /// Get the app's WebView information by app ID.
    /// </summary>
    /// <param name="appId"></param>
    /// <returns></returns>
    private (WebView2? WebView, bool IsReady) GetWebViewInfo(string appId)
    {
        var page = GetPage(appId);
        return (page?.WebView, page?.IsReady ?? false);
    }

    private WebViewPageBase? GetPage(string appId) => appId switch
    {
        AppConst.AppIdZalo => ZaloPage,
        AppConst.AppIdTeams => TeamsPage,
        AppConst.AppIdMessenger => MessengerPage,
        AppConst.AppIdClaude => ClaudePage,
        _ => _customPages.TryGetValue(appId, out var p) ? p : null
    };

    private List<WebViewPageBase> GetPages() => _tabs.Values.Select(t => t.Page).OfType<WebViewPageBase>().ToList();
    #endregion

    #region Event screen operation
    private void Back_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(_activeTab)) return;
        if (_tabs.TryGetValue(_activeTab, out var entry))
        {
            try
            {
                var (webView, _) = GetWebViewInfo(entry.AppId);
                if (webView != null && webView.CanGoBack)
                {
                    webView.GoBack();
                }
            }
            catch (Exception ex)
            {
                AppLogger.Log($"[MainWindow] Back_Click: {entry.AppId} error: {ex.Message}", ex);
            }
        }
    }

    private void Reload_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(_activeTab)) return;

        if (_tabs.TryGetValue(_activeTab, out var entry))
        {
            try
            {
                var (webView, _) = GetWebViewInfo(entry.AppId);
                webView?.Reload();
            }
            catch (Exception ex)
            {
                AppLogger.Log($"[MainWindow] Reload_Click: {entry.AppId} error: {ex.Message}", ex);
            }
        }
    }

    private void Share_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(_activeTab)) return;
        if (_tabs.TryGetValue(_activeTab, out var entry))
        {
            try
            {
                var (webView, _) = GetWebViewInfo(entry.AppId);
                string? currentUrl = webView?.CoreWebView2?.Source ?? webView?.Source?.ToString();

                if (!string.IsNullOrEmpty(currentUrl))
                {
                    var dataPackage = new DataPackage();
                    dataPackage.SetText(currentUrl);
                    Clipboard.SetContent(dataPackage);
                }
            }
            catch (Exception ex)
            {
                AppLogger.Log($"[MainWindow] Share_Click: {entry.AppId} error: {ex.Message}", ex);
            }
        }
    }

    private void Window_KeyUp(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Tab)
        {
            _isTabHeld = false;
        }
    }

    private void Window_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        // Track Alt key held
        if (e.Key == VirtualKey.Menu)
        {
            _isTabHeld = true;
            e.Handled = true;
            return;
        }

        if (!_isTabHeld) return;

        var menuItems = NavView.MenuItems.OfType<NavigationViewItem>().Where(i => i.Visibility == Visibility.Visible).ToList();
        int currentIndex = NavView.SelectedItem is NavigationViewItem selectedItem ? menuItems.IndexOf(selectedItem) : -1;

        switch (e.Key)
        {
            // Alt + ` (~) 
            case (VirtualKey)0xC0:
                int nextIndex = (currentIndex + 1) % menuItems.Count;
                NavView.SelectedItem = menuItems[nextIndex];
                e.Handled = true;
                break;

            case VirtualKey.F5:
                if (string.IsNullOrEmpty(_activeTab)) break;
                if (_tabs.TryGetValue(_activeTab, out var entry))
                {
                    var (webView, _) = GetWebViewInfo(entry.AppId);
                    webView?.Reload();
                }
                e.Handled = true;
                break;

            case VirtualKey.Number1: case VirtualKey.NumberPad1: SelectTabByIndex(menuItems, 0); e.Handled = true; break;
            case VirtualKey.Number2: case VirtualKey.NumberPad2: SelectTabByIndex(menuItems, 1); e.Handled = true; break;
            case VirtualKey.Number3: case VirtualKey.NumberPad3: SelectTabByIndex(menuItems, 2); e.Handled = true; break;
            case VirtualKey.Number4: case VirtualKey.NumberPad4: SelectTabByIndex(menuItems, 3); e.Handled = true; break;
            case VirtualKey.Number5: case VirtualKey.NumberPad5: SelectTabByIndex(menuItems, 4); e.Handled = true; break;
            case VirtualKey.Number6: case VirtualKey.NumberPad6: SelectTabByIndex(menuItems, 5); e.Handled = true; break;
            case VirtualKey.Number7: case VirtualKey.NumberPad7: SelectTabByIndex(menuItems, 6); e.Handled = true; break;
            case VirtualKey.Number8: case VirtualKey.NumberPad8: SelectTabByIndex(menuItems, 7); e.Handled = true; break;
            case VirtualKey.Number9: case VirtualKey.NumberPad9: SelectTabByIndex(menuItems, 8); e.Handled = true; break;
        }
    }

    private void OnShortcutFromWebView(WebViewKeyCombo combo) => HandleShortcut(combo);

    private void HandleShortcut(WebViewKeyCombo combo)
    {
        var menuItems = NavView.MenuItems.OfType<NavigationViewItem>().Where(i => i.Visibility == Visibility.Visible).ToList();
        int currentIndex = NavView.SelectedItem is NavigationViewItem selectedItem ? menuItems.IndexOf(selectedItem) : -1;
        if (menuItems.Count == 0) return;

        switch (combo.Action)
        {
            case WebViewKeyAction.SwitchTab:
                SelectTabByIndex(menuItems, combo.TabIndex - 1);
                break;

            case WebViewKeyAction.NextTab:
                int next = (currentIndex + 1 + menuItems.Count) % menuItems.Count;
                NavView.SelectedItem = menuItems[next];
                break;

            case WebViewKeyAction.PrevTab:
                int prevIndex = (currentIndex - 1 + menuItems.Count) % menuItems.Count;
                NavView.SelectedItem = menuItems[prevIndex];
                break;

            case WebViewKeyAction.RefreshPage:
                if (string.IsNullOrEmpty(_activeTab)) break;

                if (_tabs.TryGetValue(_activeTab, out var entry))
                {
                    var (webView, _) = GetWebViewInfo(entry.AppId);
                    webView?.Reload();
                }
                break;
        }
    }

    private void SelectTabByIndex(List<NavigationViewItem> menuItems, int index)
    {
        if (index < menuItems.Count)
            NavView.SelectedItem = menuItems[index];
    }
    #endregion

    #region Events on the menu

    internal void AddCustomServerTab(CustomServerInfo info)
    {
        if (_tabs.ContainsKey(info.Id)) return;

        var page = new CustomServerPage(info)
        {
            Visibility = Visibility.Collapsed,
            IsTabEnabled = info.IsEnabled,
            NotificationsEnabled = info.NotificationsEnabled
        };
        ContentGrid.Children.Add(page);

        var navItem = new NavigationViewItem
        {
            Content = info.Name,
            Tag = info.Id,
            Icon = BuildIcon(info),
            Visibility = info.IsEnabled ? Visibility.Visible : Visibility.Collapsed,
        };
        NavView.MenuItems.Add(navItem);
        UpdateNavItemTooltips();

        _customPages[info.Id] = page;
        _tabs[info.Id] = (page, info.Id, null!);
    }

    /// <summary>
    /// Apply changed settings immediately: close hidden tabs, load the ones that receive notifications.
    /// </summary>
    internal void ApplyServerSettings(IEnumerable<CustomServerInfo> servers)
    {
        foreach (var server in servers)
        {
            if (!_tabs.TryGetValue(server.Id, out var entry) || entry.Page is not WebViewPageBase page) continue;

            bool switched = page.NotificationsEnabled != server.NotificationsEnabled;
            page.IsTabEnabled = server.IsEnabled;
            page.NotificationsEnabled = server.NotificationsEnabled;

            if (!page.IsTabEnabled)
            {
                page.Unload();
                continue;
            }

            if (switched) page.ApplyNotificationSwitch();
            else if (page.KeepsPageLoaded) _ = page.LoadAsync();

            if (page.Visibility != Visibility.Visible) _ = page.EnterBackgroundAsync();
        }
    }

    internal void RemoveCustomServerTab(string id)
    {
        if (!_tabs.TryGetValue(id, out var entry)) return;

        // If it's the active tab, show welcome screen
        if (_activeTab == id)
        {
            WelcomeView.Visibility = Visibility.Visible;
            NavView.SelectedItem = null;
            _activeTab = string.Empty;
        }

        // Close the WebView, then remove page from visual tree
        (entry.Page as WebViewPageBase)?.Unload();
        ContentGrid.Children.Remove((UIElement)entry.Page);

        // Remove NavItem
        var navItem = NavView.MenuItems
            .OfType<NavigationViewItem>()
            .FirstOrDefault(i => i.Tag?.ToString() == id);
        if (navItem is not null)
            NavView.MenuItems.Remove(navItem);

        _tabs.Remove(id);
        _customPages.Remove(id);
    }

    internal void UpdateCustomServerTab(string id, CustomServerInfo server, string url)
    {
        var navItem = NavView.MenuItems
        .OfType<NavigationViewItem>()
        .FirstOrDefault(i => i.Tag?.ToString() == id);
        if (navItem is not null)
        {
            SetNameAndIcon(navItem, server);
            UpdateNavItemTooltips();
        }
        if (_customPages.TryGetValue(id, out var page))
            page.NavigateTo(url);
    }

    private static void SetNameAndIcon(NavigationViewItem item, CustomServerInfo server)
    {
        item.Content = server.Name;
        item.Icon = BuildIcon(server);
    }

    internal async void NavigateToSettings()
    {
        NavView.SelectedItem = NavView.SettingsItem;
        await SwitchTab(AppConst.TabSettings);
    }

    internal async void NavigateToTab(string appId)
    {
        string? tag = _tabs.FirstOrDefault(kv => kv.Value.AppId == appId).Key;
        if (tag is null) return;

        var navItem = NavView.MenuItems
            .OfType<NavigationViewItem>()
            .FirstOrDefault(i => i.Tag?.ToString() == tag);

        if (navItem is not null)
            NavView.SelectedItem = navItem;

        await SwitchTab(tag);
    }

    private async void NavView_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.IsSettingsSelected)
        {
            if (_activeTab == AppConst.TabSettings) return;
            await SwitchTab(AppConst.TabSettings);
            return;
        }

        string tag = args.SelectedItem is NavigationViewItem item
            ? item.Tag?.ToString() ?? string.Empty : string.Empty;

        if (tag == _activeTab) return;

        await SwitchTab(tag);
    }

    private async Task SwitchTab(string page)
    {
        if (WelcomeView.Visibility == Visibility.Visible)
            WelcomeView.Visibility = Visibility.Collapsed;

        _activeTab = page;
        if (!string.IsNullOrEmpty(page) && page != AppConst.TabSettings)
            AppSettings.Set(AppConst.LastTabKey, page);

        var suspendTasks = new List<Task>();
        foreach (var (tag, (element, appId, _)) in _tabs)
        {
            if (tag == page)
            {
                element.Visibility = Visibility.Visible;
                OnTabShown(appId);
            }
            else if (element.Visibility == Visibility.Visible)
            {
                element.Visibility = Visibility.Collapsed;
                suspendTasks.Add(GetPage(appId)?.EnterBackgroundAsync() ?? Task.CompletedTask);
            }
        }

        await Task.WhenAll(suspendTasks);
    }

    private void OnTabShown(string appId)
    {
        NotificationService.Instance.SetActiveTab(appId);

        GetPage(appId)?.OnShown();

        if (!string.IsNullOrEmpty(appId))
            NotificationService.Instance.ClearBadge(appId);
    }

    /// <summary>
    /// Remove the badge from the open tab.
    /// </summary>
    /// <param name="appId"></param>
    /// <param name="count"></param>
    private void OnTabBadgeChanged(string appId, int count)
    {
        // Find the tag corresponding to the appId
        string? tag = _tabs.FirstOrDefault(kv => kv.Value.AppId == appId).Key;
        if (tag is null) return;

        var navItem = NavView.MenuItems
            .OfType<NavigationViewItem>()
            .FirstOrDefault(i => i.Tag?.ToString() == tag);

        if (navItem is null) return;

        navItem.InfoBadge = count > 0 ? new InfoBadge { Value = count } : null;
    }

    /// <summary>
    /// Rearrange the custom servers in the menu.
    /// </summary>
    private void RebuildCustomNavItems()
    {
        var servers = SettingPage.CustomServers.ToList();

        // Delete old custom item + hide/show the default tabs based on IsEnable, in one iteration
        var fixedItems = NavView.MenuItems.OfType<NavigationViewItem>()
            .Where(i => CustomServerInfo.IsDefaultServer(i.Tag?.ToString() ?? string.Empty))
            .ToDictionary(i => i.Tag?.ToString() ?? String.Empty, i => i);

        NavView.MenuItems.Clear();
        foreach (var s in servers.OrderBy(s => s.Order))
        {
            if (fixedItems.TryGetValue(s.Id, out var fixedItem))
            {
                if (s.Id == AppConst.TabClaude) SetNameAndIcon(fixedItem, s);
                fixedItem.Visibility = s.IsEnabled ? Visibility.Visible : Visibility.Collapsed;
                NavView.MenuItems.Add(fixedItem);
                continue;
            }

            var navItem = new NavigationViewItem
            {
                Content = s.Name,
                Tag = s.Id,
                Visibility = s.IsEnabled ? Visibility.Visible : Visibility.Collapsed,
                Icon = BuildIcon(s)
            };
            ToolTipService.SetToolTip(navItem, s.Name);
            NavView.MenuItems.Add(navItem);
        }

        // Refresh tooltip shortcut number
        UpdateNavItemTooltips();
        ApplyServerSettings(servers);
    }

    private static IconElement BuildIcon(CustomServerInfo s)
    {
        string path = ServerIcon.ResolvePath(s.IconName);
        if (s.IconType == IconType.Image && File.Exists(path))
            return new ImageIcon { Source = new BitmapImage(new Uri(path, UriKind.Absolute)) };
        return new FontIcon
        {
            FontFamily = new FontFamily("Segoe MDL2 Assets"),
            Glyph = s.IconType == IconType.Glyph ? s.IconName : "\uE774"
        };
    }
    #endregion

    #region Theme
    private static void SaveTheme(string theme)
    {
        AppSettings.Set(AppConst.ThemeKey, theme);
    }

    private static string LoadTheme()
    {
        return AppSettings.Get(AppConst.ThemeKey) ?? AppConst.ThemeSystem;
    }

    private void ApplyTheme(string theme)
    {
        switch (theme)
        {
            case AppConst.ThemeDark:
                DarkModeToggle.IsChecked = true;
                ((FrameworkElement)Content).RequestedTheme = ElementTheme.Dark;
                ThemeIcon.Glyph = Glyphlight;
                ApplyTitleBarTheme(true);
                break;

            case AppConst.ThemeLight:
                ((FrameworkElement)Content).RequestedTheme = ElementTheme.Light;
                ThemeIcon.Glyph = GlyphDark;
                ApplyTitleBarTheme(false);
                break;

            default:
                ((FrameworkElement)Content).RequestedTheme = ElementTheme.Default;
                ApplyTitleBarTheme(false);
                break;
        }
    }

    private void DarkMode_Checked(object sender, RoutedEventArgs e)
    {
        ThemeIcon.Glyph = Glyphlight;
        ((FrameworkElement)Content).RequestedTheme = ElementTheme.Dark;
        SaveTheme(AppConst.ThemeDark);
        UpdateIcons();
        ApplyTitleBarTheme(true);
    }

    private void DarkMode_Unchecked(object sender, RoutedEventArgs e)
    {
        ThemeIcon.Glyph = GlyphDark;
        ((FrameworkElement)Content).RequestedTheme = ElementTheme.Light;
        SaveTheme(AppConst.ThemeLight);
        UpdateIcons();
        ApplyTitleBarTheme(false);
    }

    private void ApplyTitleBarTheme(bool isDark)
    {
        if (isDark)
        {
            _appWindow.TitleBar.ButtonForegroundColor = Windows.UI.Color.FromArgb(255, 255, 255, 255);
            _appWindow.TitleBar.ButtonBackgroundColor = Windows.UI.Color.FromArgb(0, 0, 0, 0);

            _appWindow.TitleBar.ButtonHoverBackgroundColor = Windows.UI.Color.FromArgb(50, 255, 255, 255);
            _appWindow.TitleBar.ButtonPressedBackgroundColor = Windows.UI.Color.FromArgb(90, 255, 255, 255);

            _appWindow.TitleBar.ButtonInactiveForegroundColor = Windows.UI.Color.FromArgb(255, 80, 80, 80);
        }
        else
        {
            _appWindow.TitleBar.ButtonForegroundColor = Windows.UI.Color.FromArgb(255, 0, 0, 0);
            _appWindow.TitleBar.ButtonBackgroundColor = Windows.UI.Color.FromArgb(0, 0, 0, 0);

            _appWindow.TitleBar.ButtonHoverBackgroundColor = Windows.UI.Color.FromArgb(30, 0, 0, 0);
            _appWindow.TitleBar.ButtonPressedBackgroundColor = Windows.UI.Color.FromArgb(60, 0, 0, 0);

            _appWindow.TitleBar.ButtonInactiveForegroundColor = Windows.UI.Color.FromArgb(255, 200, 200, 200);
        }
    }
    private void UpdateIcons()
    {
        ElementTheme theme = ((FrameworkElement)Content).ActualTheme;

        if (theme == ElementTheme.Dark)
        {
            MessengerIcon.Source = _messengerLight;
            ZaloIcon.Source = _zaloLight;
            TeamsIcon.Source = _teamsLight;
        }
        else
        {
            MessengerIcon.Source = _messengerDark;
            ZaloIcon.Source = _zaloDark;
            TeamsIcon.Source = _teamsDark;
        }
    }
    #endregion
}
