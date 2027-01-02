using All_in_One_Messenger.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using System;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Windows.Foundation;

namespace All_in_One_Messenger.Helper;

public abstract class WebViewPageBase : Page
{
    private static readonly TimeSpan SuspendDelay = TimeSpan.FromMilliseconds(500);

    private WebView2? _webView;
    private TaskCompletionSource? _firstNavigation;
    private bool _isReady = false;
    private int _activeDownloads = 0;
    private string? _notificationScriptId;
    private bool _reloadPending = false;
    private DateTime _lastUsedAt = DateTime.UtcNow;
    private bool _notificationsEnabled = false;
    private bool _isTabEnabled = true;
    private bool _isWindowAway = false;

    public bool IsReady => _isReady;

    /// <summary>
    /// The live WebView, or null while the tab is not loaded.
    /// </summary>
    public WebView2? WebView => _webView;

    /// <summary>
    /// The panel the WebView is placed in. The WebView is created on demand because
    /// a WebView2 control cannot be reused once it has been closed.
    /// </summary>
    protected abstract Panel WebViewHost { get; }
    public abstract string AppId { get; }
    public abstract Uri StartUri { get; }

    /// <summary>The bell of this tab in the settings.</summary>
    public bool NotificationsEnabled
    {
        get => _notificationsEnabled;
        set { _notificationsEnabled = value; OnSwitchesChanged(); }
    }

    /// <summary>True: stays loaded and running to receive notifications. False: sleeps while it is not in use.</summary>
    public virtual bool KeepsPageLoaded => NotificationsEnabled;

    /// <summary>False when the user has hidden this tab from the menu.</summary>
    public bool IsTabEnabled
    {
        get => _isTabEnabled;
        set { _isTabEnabled = value; OnSwitchesChanged(); }
    }

    /// <summary>The open tab of a window that can be seen. Any other tab may sleep.</summary>
    private bool IsInUse => Visibility == Visibility.Visible && !_isWindowAway;

    /// <summary>Called after NotificationsEnabled or IsTabEnabled has been set.</summary>
    protected virtual void OnSwitchesChanged() { }

    private TypedEventHandler<object, WindowVisibilityChangedEventArgs>? _visibilityHandler;

    protected WebViewPageBase()
    {
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    #region Lifecycle
    /// <summary>
    /// Create the WebView if it is not loaded yet.
    /// The returned task completes when the first navigation ends (successfully or not).
    /// </summary>
    public Task LoadAsync()
    {
        if (_webView is null || _firstNavigation is null)
        {
            _webView = new WebView2
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch
            };
            _firstNavigation = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _lastUsedAt = DateTime.UtcNow;

            WebViewHost.Children.Insert(0, _webView);
            InitWebView(_webView, _firstNavigation);
        }

        return _firstNavigation.Task;
    }

    /// <summary>
    /// Close the WebView and its browser processes to release memory. The session stays on disk.
    /// </summary>
    public virtual void Unload()
    {
        if (_webView is null) return;

        _webView = null;
        _isReady = false;
        _activeDownloads = 0;
        _notificationScriptId = null;
        _reloadPending = false;
        _firstNavigation?.TrySetResult();
        _firstNavigation = null;

        // Includes hidden popup WebViews that are still waiting for a redirect
        foreach (var webView in WebViewHost.Children.OfType<WebView2>().ToList())
        {
            WebViewHost.Children.Remove(webView);
            webView.Close();
        }

        // The browser process exits with its last WebView → the next load needs a new environment
        WebViewProfileHelper.InvalidateProfile(AppId);
        NotificationService.Instance.ClearBadge(AppId);
    }

    /// <summary>
    /// Apply a changed NotificationsEnabled. Never interrupts a call, media playback or a download.
    /// </summary>
    public void ApplyNotificationSwitch()
    {
        if (_webView?.CoreWebView2 is not { } core || !_isReady)
        {
            ReloadWithSettings(); // nothing to lose yet
        }
        else if (!UsesSiteScripts)
        {
            return;
        }
        else if (!NotificationsEnabled)
        {
            // The page can stay open: messages of the script are ignored from now on
            _reloadPending = false;
            _ = StopNotificationsAsync(core);
        }
        else if (_notificationScriptId is null)
        {
            // The script only works when it runs before the scripts of the website
            _reloadPending = true;
            ReloadIfPending();
        }
    }

    /// <summary>
    /// Load the page again for a switch that could not be applied before. Call regularly.
    /// </summary>
    public void ReloadIfPending()
    {
        if (!_reloadPending || IsInUse) return;
        if (_webView?.CoreWebView2 is { } core && IsBusy(core)) return;

        ReloadWithSettings();
    }

    private void ReloadWithSettings()
    {
        Unload();
        if (IsInUse || KeepsPageLoaded) _ = LoadAsync();
    }

    private async Task StopNotificationsAsync(CoreWebView2 core)
    {
        try
        {
            if (_notificationScriptId is { } id) core.RemoveScriptToExecuteOnDocumentCreated(id);
            _notificationScriptId = null;
            NotificationService.Instance.ClearBadge(AppId);

            await WebViewNotificationHelper.ApplyPermissionsAsync(core, enabled: false);
        }
        catch (Exception ex)
        {
            AppLogger.Log($"[WebViewPageBase] StopNotifications:{AppId} error: {ex.Message}", ex);
        }
    }

    /// <summary>
    /// Call after the tab becomes visible.
    /// </summary>
    public void OnShown()
    {
        _lastUsedAt = DateTime.UtcNow;
        _ = LoadAsync();
        WakeUp();
    }

    /// <summary>
    /// Call when the window has been minimized for a while (true) and when it is back (false).
    /// Until then the open tab is treated like a hidden one.
    /// </summary>
    public void SetWindowAway(bool away)
    {
        if (_isWindowAway == away) return;

        _isWindowAway = away;
        if (Visibility != Visibility.Visible) return;

        if (away) _ = EnterBackgroundAsync();
        else OnShown();
    }

    /// <summary>
    /// Call after the tab is hidden, or when NotificationsEnabled changes while it is hidden.
    /// </summary>
    public async Task EnterBackgroundAsync()
    {
        if (!_isReady || _webView?.CoreWebView2 is not { } core) return;

        try
        {
            if (KeepsPageLoaded)
            {
                // Do not suspend: a suspended page stops its timers and can miss new messages.
                // Low only trims memory, scripts keep running.
                WakeUp();
                core.MemoryUsageTargetLevel = CoreWebView2MemoryUsageTargetLevel.Low;
            }
            else
            {
                // The WebView only becomes invisible some time after the page is collapsed;
                // suspending before that always fails with ERROR_INVALID_STATE.
                await Task.Delay(SuspendDelay);
                if (_webView?.CoreWebView2 != core || KeepsPageLoaded || IsInUse) return;

                if (!IsBusy(core) && !core.IsSuspended) await core.TrySuspendAsync();
            }
        }
        catch (COMException)
        {
            // TrySuspendAsync fails with COMException (0x8007139F) when the WebView
            // is mid-navigation or in an invalid state for suspension.
            // This is expected and safe to ignore — suspend is a best-effort optimization.
        }
        catch (Exception ex)
        {
            AppLogger.Log($"[WebViewPageBase] EnterBackground:{AppId} error: {ex.Message}", ex);
        }
    }

    /// <summary>
    /// How long a tab that does not wait for notifications has not been used. Null while it must stay open.
    /// Call regularly: a page that could not be suspended before gets another chance.
    /// </summary>
    public IdleTab<WebViewPageBase>? CheckIdle()
    {
        if (_webView is null) return null;

        var core = _webView.CoreWebView2;
        if (KeepsPageLoaded || IsInUse || (core is not null && IsBusy(core)))
        {
            _lastUsedAt = DateTime.UtcNow;
            return null;
        }

        bool isAsleep = core is not null && IsAsleep(core);
        if (!isAsleep) _ = EnterBackgroundAsync();
        return new(this, DateTime.UtcNow - _lastUsedAt, isAsleep);
    }

    private static bool IsAsleep(CoreWebView2 core)
    {
        try { return core.IsSuspended; }
        catch (Exception) { return false; } // the browser process has crashed or exited
    }

    /// <summary>
    /// Remove what the website can download again. Logins, settings and messages stay.
    /// </summary>
    public async Task ClearCacheAsync()
    {
        try
        {
            if (_webView is null)
            {
                string path = WebViewProfileHelper.GetPath(AppId);
                await Task.Run(() => WebViewCache.Delete(path));
            }
            else if (_webView.CoreWebView2 is { } core)
            {
                await core.Profile.ClearBrowsingDataAsync(
                    CoreWebView2BrowsingDataKinds.DiskCache | CoreWebView2BrowsingDataKinds.CacheStorage);
            }
        }
        catch (Exception ex)
        {
            AppLogger.Log($"[WebViewPageBase] ClearCache:{AppId} error: {ex.Message}", ex);
        }
    }

    // A call, media playback or a download must not be interrupted
    private bool IsBusy(CoreWebView2 core)
    {
        try { return _activeDownloads > 0 || core.IsDocumentPlayingAudio; }
        catch (Exception) { return false; } // the browser process has crashed or exited
    }

    private void WakeUp()
    {
        if (_webView?.CoreWebView2 is not { } core) return;

        try
        {
            if (core.IsSuspended) core.Resume();
            core.MemoryUsageTargetLevel = CoreWebView2MemoryUsageTargetLevel.Normal;
        }
        catch (Exception ex)
        {
            AppLogger.Log($"[WebViewPageBase] WakeUp:{AppId} error: {ex.Message}", ex);
        }
    }
    #endregion

    /// <summary>
    /// Handling the initialization of the webview.
    /// </summary>
    private async void InitWebView(WebView2 webView, TaskCompletionSource firstNavigation)
    {
        try
        {
            var env = await WebViewProfileHelper.GetOrCreateAsync(AppId);
            if (_webView != webView) return; // unloaded while waiting

            await webView.EnsureCoreWebView2Async(env);
            if (_webView != webView) return;

            var core = webView.CoreWebView2;

            ConfigureWebView(core, webView, CanOpenExternally);

            core.PermissionRequested += (s, a) =>
                WebViewNotificationHelper.HandlePermissionRequest(a, SiteNotificationsEnabled);

            core.WebMessageReceived += (s, e) =>
            {
                string raw;
                try { raw = e.TryGetWebMessageAsString(); }
                catch (ArgumentException) { return; } // the website sent something else than text
                OnWebMessage(raw);
            };

            core.DownloadStarting += (s, e) => TrackDownload(webView, e.DownloadOperation);

            await WebViewShortcutHelper.InjectAsync(core);
            if (SiteNotificationsEnabled)
            {
                var scriptId = await WebViewNotificationHelper.InjectNotificationHookAsync(core);
                if (_webView != webView) return;
                _notificationScriptId = scriptId;
            }

            await BlockBrowserNotificationsAsync(core);
            if (_webView != webView) return;

            // Hook to page-specific setup (session detector, v.v.)
            OnCoreWebView2Ready(core);

            // Apply the app theme to the WebView immediately after initialization
            ApplyColorSchemeFromCurrentTheme();

            core.NavigationCompleted += (s, e) =>
            {
                if (_isReady || _webView != webView) return;

                _isReady = true;
                firstNavigation.TrySetResult();
                if (!IsInUse) _ = EnterBackgroundAsync();
            };

            webView.Source = StartUri;
        }
        catch (Exception ex)
        {
            if (_webView != webView) return; // closed during initialization

            AppLogger.Log($"[WebViewPageBase] InitWebView:{AppId} error: {ex.Message}", ex);
            Unload(); // allow another attempt the next time the tab is opened
        }
    }

    /// <summary>
    /// Keep Edge from showing its own notifications while the switch is off.
    /// A WebView2 Runtime that is too old for this must not keep the website from opening.
    /// </summary>
    private async Task BlockBrowserNotificationsAsync(CoreWebView2 core)
    {
        try
        {
            core.NotificationReceived += (s, e) => e.Handled = !SiteNotificationsEnabled;
            await WebViewNotificationHelper.ApplyPermissionsAsync(core, SiteNotificationsEnabled);
        }
        catch (Exception ex)
        {
            AppLogger.Log($"[WebViewPageBase] BlockBrowserNotifications:{AppId} error: {ex.Message}", ex);
        }
    }

    private void TrackDownload(WebView2 webView, CoreWebView2DownloadOperation download)
    {
        _activeDownloads++;
        download.StateChanged += (s, _) =>
        {
            if (s.State != CoreWebView2DownloadState.InProgress && _webView == webView && _activeDownloads > 0)
                _activeDownloads--;
        };
    }

    /// <summary>
    /// False for a page of the app itself: it does not need the scripts that read notifications out of a website.
    /// </summary>
    protected virtual bool UsesSiteScripts => true;

    /// <summary>
    /// Whether a new window of the page may be opened. Websites also use links of other programs, e.g. mailto:.
    /// </summary>
    protected virtual bool CanOpenExternally(string uri) => true;

    private bool SiteNotificationsEnabled => UsesSiteScripts && NotificationsEnabled;

    /// <summary>
    /// Called for every text message sent by the page.
    /// </summary>
    protected virtual void OnWebMessage(string raw) => WebViewNotificationHelper.HandleWebMessage(AppId, raw, SiteNotificationsEnabled);

    /// <summary>
    /// Override to add page-specific logic (e.g., session detector, special configuration).
    /// </summary>
    /// <param name="core"></param>
    protected virtual void OnCoreWebView2Ready(CoreWebView2 core) { }

    /// <summary>
    /// Configure for WebView.
    /// </summary>
    /// <param name="core"></param>
    private static void ConfigureWebView(CoreWebView2 core, WebView2 webViewControl, Func<string, bool> canOpenExternally)
    {
        core.NewWindowRequested += async (s, e) =>
        {
            e.Handled = true;
            if (!canOpenExternally(e.Uri)) return;

            if (!string.IsNullOrEmpty(e.Uri) && e.Uri != "about:blank")
            {
                if (e.Uri.StartsWith("https://business.facebook.com/", StringComparison.OrdinalIgnoreCase))
                {
                    webViewControl.CoreWebView2.Navigate(e.Uri);
                    return;
                }
                // There's a real URI → open an external browser
                Process.Start(new ProcessStartInfo
                {
                    FileName = e.Uri,
                    UseShellExecute = true
                });
                return;
            }

            // Blank popup → create a hidden WebView2 to catch the redirect, DO NOT use the current core.
            var deferral = e.GetDeferral();
            try
            {
                var hiddenWebView = new WebView2
                {
                    Visibility = Visibility.Collapsed
                };

                if (webViewControl.Parent is Panel parent)
                    parent.Children.Add(hiddenWebView);

                await hiddenWebView.EnsureCoreWebView2Async(
                    webViewControl.CoreWebView2.Environment);

                e.NewWindow = hiddenWebView.CoreWebView2;
                deferral.Complete();

                // Capture the actual URL after the redirect
                hiddenWebView.CoreWebView2.NavigationStarting += (ns, ne) =>
                {
                    if (ne.Uri.StartsWith("about:") ||
                        ne.Uri.StartsWith("data:") ||
                        ne.Uri.StartsWith("blob:"))
                        return;

                    ne.Cancel = true;

                    // Open the actual URL in an external browser
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = ne.Uri,
                        UseShellExecute = true
                    });

                    // Clean up hidden webview
                    hiddenWebView.Close();
                    if (webViewControl.Parent is Panel p)
                        p.Children.Remove(hiddenWebView);
                };
            }
            catch
            {
                deferral.Complete();
            }
        };

        // Disable unnecessary browser features to reduce interference and optimize performance
        var settings = core.Settings;
        settings.IsStatusBarEnabled = false;
        settings.IsZoomControlEnabled = false;
        settings.IsBuiltInErrorPageEnabled = false;
        settings.IsPinchZoomEnabled = false;
        settings.IsGeneralAutofillEnabled = true;
        settings.IsPasswordAutosaveEnabled = true;
        settings.AreBrowserAcceleratorKeysEnabled = false;
        settings.IsSwipeNavigationEnabled = false;
        // Turn on to debug and test
        settings.AreDefaultContextMenusEnabled = true;
    }

    /// <summary>
    /// Load and unload webview.
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        ActualThemeChanged += OnActualThemeChanged;

        if (App.MainWindow is null) return;

        try
        {
            _visibilityHandler = (s, args) => { };

            App.MainWindow.VisibilityChanged += _visibilityHandler;
        }
        catch (Exception ex)
        {
            AppLogger.Log($"[WebViewPageBase] OnLoaded:{AppId} error: {ex.Message}", ex);
        }
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        ActualThemeChanged -= OnActualThemeChanged;

        if (App.MainWindow is not null && _visibilityHandler is not null)
            App.MainWindow.VisibilityChanged -= _visibilityHandler;
    }

    /// <summary>
    /// Theme synchronization
    /// </summary>
    private void ApplyColorSchemeFromCurrentTheme()
    {
        if (WebView?.CoreWebView2 is not { } core)
            return;

        if (App.MainWindow?.Content is not FrameworkElement root)
            return;

        core.Profile.PreferredColorScheme =
            root.ActualTheme == ElementTheme.Dark
                ? CoreWebView2PreferredColorScheme.Dark
                : CoreWebView2PreferredColorScheme.Light;
    }

    private void OnActualThemeChanged(FrameworkElement sender, object args)
    {
        ApplyColorSchemeFromCurrentTheme();
    }
}