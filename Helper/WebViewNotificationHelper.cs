using All_in_One_Messenger.Services;
using Microsoft.Web.WebView2.Core;
using System;
using System.Text.Json;
using System.Threading.Tasks;

namespace All_in_One_Messenger.Helper;

public static class WebViewNotificationHelper
{
    /// <summary>
    /// Inject the notification script, only for websites whose notifications are on.
    /// Call EnsureCoreWebView2Async after, BEFORE set the Source.
    /// Block the window.Notification API and send messages to WinUI.
    /// Returns the id needed to remove the script again.
    /// </summary>
    public static async Task<string> InjectNotificationHookAsync(CoreWebView2 webView)
    {
        return await webView.AddScriptToExecuteOnDocumentCreatedAsync(EmbeddedScript.Read("notifications.js"));
    }

    /// <summary>
    /// A permission granted earlier stays in the profile and is not requested again, so update it here.
    /// </summary>
    public static async Task ApplyPermissionsAsync(CoreWebView2 webView, bool enabled)
    {
        var (from, to) = enabled
            ? (CoreWebView2PermissionState.Deny, CoreWebView2PermissionState.Default)
            : (CoreWebView2PermissionState.Allow, CoreWebView2PermissionState.Deny);

        var settings = await webView.Profile.GetNonDefaultPermissionSettingsAsync();
        foreach (var setting in settings)
        {
            if (setting.PermissionKind == CoreWebView2PermissionKind.Notifications && setting.PermissionState == from)
                await webView.Profile.SetPermissionStateAsync(setting.PermissionKind, setting.PermissionOrigin, to);
        }
    }

    /// <summary>
    /// Answer permission requests of the website: microphone and camera are granted,
    /// notifications follow the switch in the settings.
    /// </summary>
    public static void HandlePermissionRequest(CoreWebView2PermissionRequestedEventArgs args, bool notificationsEnabled)
    {
        switch (args.PermissionKind)
        {
            case CoreWebView2PermissionKind.Notifications:
                args.State = notificationsEnabled ? CoreWebView2PermissionState.Allow : CoreWebView2PermissionState.Deny;
                break;
            case CoreWebView2PermissionKind.Microphone:
            case CoreWebView2PermissionKind.Camera:
                args.State = CoreWebView2PermissionState.Allow;
                break;
            case CoreWebView2PermissionKind.UnknownPermission:
                break;
            case CoreWebView2PermissionKind.Geolocation:
                break;
            case CoreWebView2PermissionKind.OtherSensors:
                break;
            case CoreWebView2PermissionKind.ClipboardRead:
                break;
            case CoreWebView2PermissionKind.MultipleAutomaticDownloads:
                break;
            case CoreWebView2PermissionKind.FileReadWrite:
                break;
            case CoreWebView2PermissionKind.Autoplay:
                break;
            case CoreWebView2PermissionKind.LocalFonts:
                break;
            case CoreWebView2PermissionKind.MidiSystemExclusiveMessages:
                break;
            case CoreWebView2PermissionKind.WindowManagement:
                break;
            case CoreWebView2PermissionKind.PersistentStorage:
                break;
            default:
                args.State = CoreWebView2PermissionState.Deny;
                break;
        }
    }

    /// <summary>
    /// Handling messages from WebView
    /// Call in the WebMessageReceived handler of each page.
    /// Automatically forward to NotificationService if the message is in the correct format.
    /// </summary>
    /// <param name="appId">For example: "Teams", "Messenger", "Zalo"</param>
    public static void HandleWebMessage(string appId, string raw, bool notificationsEnabled)
    {
        try
        {
            using var doc = JsonDocument.Parse(raw);
            var root = doc.RootElement;

            if (!root.TryGetProperty("type", out var typeProp)) return;
            string msgType = typeProp.GetString() ?? string.Empty;

            // A page that was open when the switch was turned off still has the script
            if (!notificationsEnabled && (msgType is "badge" or "notification")) return;

            if (msgType == "badge")
            {
                int count = root.TryGetProperty("count", out var cp) ? cp.GetInt32() : 0;
                NotificationService.Instance.SetBadgeDirect(appId, count);
                return;
            }

            if (msgType == "shortcut")
            {
                string action = root.TryGetProperty("action", out var a) ? a.GetString() ?? string.Empty : string.Empty;
                if (action.Equals("switchTab"))
                {
                    int key = root.TryGetProperty("key", out var k) && int.TryParse(k.GetString(), out var value) ? value : 0;
                    WebViewKeyEventBus.Raise(new WebViewKeyCombo(WebViewKeyAction.SwitchTab, key));
                }
                else if (action.Equals("nextTab"))
                {
                    WebViewKeyEventBus.Raise(new WebViewKeyCombo(WebViewKeyAction.NextTab));
                }
                else if (action.Equals("prevTab"))
                {
                    WebViewKeyEventBus.Raise(new WebViewKeyCombo(WebViewKeyAction.PrevTab));
                }
                else if (action.Equals("refreshPage"))
                {
                    WebViewKeyEventBus.Raise(new WebViewKeyCombo(WebViewKeyAction.RefreshPage));
                }

                return;
            }

            if (msgType != "notification") return;

            string title = root.TryGetProperty("title", out var t) ? t.GetString() ?? string.Empty : string.Empty;
            string body = root.TryGetProperty("body", out var b) ? b.GetString() ?? string.Empty : string.Empty;
            string icon = root.TryGetProperty("icon", out var i) ? i.GetString() ?? string.Empty : string.Empty;

            if (!NotificationFilter.ShouldProcess(appId, title, body, icon))
                return;

            NotificationService.Instance.HandleWebNotification(appId, title, body, icon);
        }
        catch (Exception ex)
        {
            AppLogger.Log($"[WebViewNotificationHelper] HandleWebMessage:{appId} error:{ex.Message}", ex);
        }
    }

    /// <summary>
    /// Tracking sessions via URL
    /// Hook into NavigationCompleted to automatically detect login status based on the URL.
    /// Each app has different URL logic — passed in via predicate.
    /// </summary>
    public static void AttachSessionDetector(string appId, CoreWebView2 webView, Func<string, bool> isLoggedInUrl, bool resetOnFalse = true)
    {
        webView.NavigationCompleted += (sender, args) =>
        {
            bool loggedIn = isLoggedInUrl(sender.Source);

            // reset=false: only set true when login is detected, do not reset when
            // navigate to a different domain (e.g., facebook.com link preview in Messenger)
            if (loggedIn || resetOnFalse)
                NotificationService.Instance.SetSession(appId, loggedIn);
        };
    }
}