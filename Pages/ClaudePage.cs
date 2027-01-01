using All_in_One_Messenger.Helper;
using All_in_One_Messenger.Services;
using All_in_One_Messenger.Services.RemoteAi;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;

namespace All_in_One_Messenger.Pages;

/// <summary>
/// Chat with Claude Code and Codex on another computer. The page is part of the app, not a website.
/// It has no network access: everything goes through <see cref="RemoteAiService"/>.
/// </summary>
public sealed partial class ClaudePage : WebViewPageBase
{
    private static readonly HttpClient _http = RemoteAiClient.CreateHttp();

    private readonly Grid _host = new();
    private readonly RemoteAiService _service = new(Connect);
    private bool _windowVisible = true;

    protected override Panel WebViewHost => _host;
    protected override bool UsesSiteScripts => false;
    public override string AppId => AppConst.AppIdClaude;
    public override Uri StartUri => new(AppConst.ClaudeUrl);

    public ClaudePage()
    {
        Content = _host;
        _service.MessageForPage += PostToPage;
        _service.NoticeRaised += ShowNotice;
        NotificationService.Instance.SetSession(AppId, true); // there is no login
        RegisterPropertyChangedCallback(VisibilityProperty, (_, _) => UpdateVisibility());
    }

    #region Window and settings
    /// <summary>
    /// A minimized window shows nothing, so there is nothing to keep up to date.
    /// </summary>
    public void SetWindowVisible(bool visible)
    {
        _windowVisible = visible;
        UpdateVisibility();
    }

    public void SetWindowActive(bool active)
    {
        _service.SetWindowActive(active);
        if (active) _ = _service.ResumeAsync();
    }

    /// <summary>
    /// Call after the link or the token has changed.
    /// </summary>
    public void Reconnect()
    {
        _service.Reconnect();
        NotificationService.Instance.ClearBadge(AppId);
        PostConfig();
    }

    private void UpdateVisibility() => _service.SetTabVisible(_windowVisible && Visibility == Visibility.Visible);

    private static RemoteAiClient? Connect()
    {
        string? token = RemoteAiSettings.Unprotect(AppSettings.Get(RemoteAiSettings.TokenKey));
        return token is not null && RemoteAiSettings.TryParseUrl(AppSettings.Get(RemoteAiSettings.UrlKey), out var url)
            ? new RemoteAiClient(_http, url, token)
            : null;
    }
    #endregion

    #region Notifications
    /// <summary>The service watches for replies, so the page is not needed for that.</summary>
    public override bool KeepsPageLoaded => false;

    protected override void OnSwitchesChanged()
    {
        bool enabled = NotificationsEnabled && IsTabEnabled;
        if (_service.NotificationsEnabled == enabled) return;

        _service.NotificationsEnabled = enabled;
        if (!enabled) NotificationService.Instance.ClearBadge(AppId);
    }

    /// <summary>
    /// The text must not say anything about the conversation.
    /// </summary>
    private void ShowNotice(RemoteAiNotice notice)
    {
        string text = notice == RemoteAiNotice.ApprovalNeeded ? "cần bạn duyệt" : "có phản hồi mới";
        NotificationService.Instance.ShowNotice(AppId, $"{GetTabName()}: {text}");
        UpdateBadge();
    }

    private void UpdateBadge() => NotificationService.Instance.SetBadgeDirect(AppId, _service.UnreadSessions);

    private static string GetTabName() =>
        AppSettings.GetCustomServers().FirstOrDefault(s => s.Id == AppConst.TabClaude)?.Name ?? AppConst.AppIdClaude;
    #endregion

    #region Page
    protected override void OnCoreWebView2Ready(CoreWebView2 core)
    {
        core.SetVirtualHostNameToFolderMapping(
            AppConst.ClaudeHost,
            Path.Combine(AppContext.BaseDirectory, "Assets", "AiChat"),
            CoreWebView2HostResourceAccessKind.Deny);

        core.NavigationStarting += (_, e) =>
            e.Cancel = !(Uri.TryCreate(e.Uri, UriKind.Absolute, out var target) && target.Host == AppConst.ClaudeHost);
    }

    public override void Unload()
    {
        base.Unload();
        _service.ResetPage();
        if (_service.UnreadSessions > 0) UpdateBadge(); // closing the page clears it
    }

    protected override bool CanOpenExternally(string uri) => PageMessage.IsWebLink(uri);

    protected override void OnWebMessage(string raw)
    {
        switch (PageMessage.Parse(raw))
        {
            case { Type: "ready" }:
                _service.ResetPage();
                PostConfig();
                break;
            case { Type: "open" } message:
                _ = _service.OpenSessionAsync(message.SessionId ?? string.Empty);
                break;
            case { Type: "send" } message:
                _ = _service.SendAsync(message.ToRequest());
                break;
            case { Type: "refresh" }:
                _ = _service.RefreshAsync();
                break;
            case { Type: "openSettings" }:
                (App.MainWindow as MainWindow)?.NavigateToSettings();
                break;
            case { Type: "openLink" } message when CanOpenExternally(message.Url ?? string.Empty):
                OpenLink(message.Url!);
                break;
            default:
                base.OnWebMessage(raw); // shortcuts
                break;
        }
    }

    private static void OpenLink(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AppLogger.Log($"[ClaudePage] OpenLink error: {ex.Message}", ex);
        }
    }

    private void PostConfig()
    {
        PostToPage(JsonSerializer.Serialize(new { type = "config", name = GetTabName(), configured = Connect() is not null }));
    }

    private void PostToPage(string json)
    {
        try
        {
            WebView?.CoreWebView2?.PostWebMessageAsJson(json);
        }
        catch (Exception ex)
        {
            AppLogger.Log($"[ClaudePage] PostToPage error: {ex.Message}", ex); // the browser process has exited
        }
    }
    #endregion
}
