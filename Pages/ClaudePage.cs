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

    /// <summary>
    /// Call when the user comes back to the window.
    /// </summary>
    public void OnWindowActivated() => _ = _service.ResumeAsync();

    /// <summary>
    /// Call after the link or the token has changed.
    /// </summary>
    public void Reconnect()
    {
        _service.Reconnect();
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
        string name = AppSettings.GetCustomServers().FirstOrDefault(s => s.Id == AppConst.TabClaude)?.Name ?? AppConst.AppIdClaude;
        PostToPage(JsonSerializer.Serialize(new { type = "config", name, configured = Connect() is not null }));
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
